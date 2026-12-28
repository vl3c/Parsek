using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Threading;
using HarmonyLib;
using KSP.UI.Screens;
using Parsek.Patches;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Strategies (S1, docs/dev/research/stock-ui-reservation-overlays-2026-09-25.md section
    /// 10 step 5): the activation and player-path deactivation predicates, their texts, the
    /// Administration hooks' targets and pairing, and the ledger-to-stock state-patch diff.
    /// </summary>
    [Collection("Sequential")]
    public class StrategyReservationTests : IDisposable
    {
        private readonly RecalculationModuleSet modules = new RecalculationModuleSet();

        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;
        private static readonly Func<double, string> Date = ut => "D" + ut.ToString("F0", IC);
        private const string Committed = "rec-committed";
        private const string Uncommitted = "rec-live";

        private readonly List<string> logLines = new List<string>();
        private readonly List<string> dialogBodies = new List<string>();

        public StrategyReservationTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = false;
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            GameStateStore.SuppressLogging = true;
            RecordingStore.SuppressLogging = true;
            GameStateStore.ResetForTesting();
            MilestoneStore.ResetForTesting();
            RecordingStore.ResetForTesting();
            LedgerOrchestrator.ResetForTesting();
            GameStateRecorder.ResetForTesting();
            GameStateRecorder.IsReplayingActions = false;
            EffectiveState.ResetCachesForTesting();
            CommittedFutureIndexCache.ResetForTesting();
            StrategyReservationGate.ResetForTesting();
            StrategyStatePatcher.ResetForTesting();
            ParsekSettings.CurrentOverrideForTesting = new ParsekSettings();
            CommittedFutureIndexCache.NowUtProviderForTesting = () => 100.0;
            StrategyReservationGate.ActiveStrategyIdsProviderForTesting = () => new List<string>();
            StrategyReservationGate.SlotLimitProviderForTesting = () => 1;
            StrategyReservationGate.StrategyTitleProviderForTesting = id => "Title of " + id;
            // Stock's own CanBeActivated / CanBeDeactivated allow unless a cell says otherwise.
            StrategyReservationGate.StockCanBeActivatedProviderForTesting = id => true;
            StrategyReservationGate.StockCanBeDeactivatedProviderForTesting = id => true;
            StockUiAdministrationDecoration.ResetForTesting();
            CommittedActionDialog.TestHookForTesting = (action, reason, detail) => dialogBodies.Add(reason);
        }

        public void Dispose()
        {
            CommittedActionDialog.TestHookForTesting = null;
            StrategyReservationGate.ResetForTesting();
            CommittedFutureIndexCache.ResetForTesting();
            GameStateRecorder.IsReplayingActions = false;
            GameStateStore.ResetForTesting();
            MilestoneStore.ResetForTesting();
            RecordingStore.ResetForTesting();
            LedgerOrchestrator.ResetForTesting();
            GameStateRecorder.ResetForTesting();
            EffectiveState.ResetCachesForTesting();
            ParsekSettings.CurrentOverrideForTesting = null;
            ParsekLog.ResetTestOverrides();
        }

        // ================================================================
        // Builders
        // ================================================================

        private static GameAction On(double ut, string id, string recordingId = null, float commitment = 0.25f)
        {
            return new GameAction
            {
                UT = ut,
                Type = GameActionType.StrategyActivate,
                StrategyId = id,
                RecordingId = recordingId,
                Commitment = commitment,
                SetupCost = 1000f
            };
        }

        private static GameAction Off(double ut, string id, string recordingId = null)
        {
            return new GameAction
            {
                UT = ut,
                Type = GameActionType.StrategyDeactivate,
                StrategyId = id,
                RecordingId = recordingId
            };
        }

        private static GameAction AdminUpgrade(double ut, int toLevel, string facilityId = "SpaceCenter/Administration")
        {
            return new GameAction
            {
                UT = ut,
                Type = GameActionType.FacilityUpgrade,
                FacilityId = facilityId,
                ToLevel = toLevel,
                FacilityCost = 1f
            };
        }

        private static CommittedFutureIndex Index(params GameAction[] rows)
        {
            return CommittedFutureIndex.Build(rows, id => id == Committed, id => null, null);
        }

        private static StrategyActivationDecision Activate(
            CommittedFutureIndex index, string id, IEnumerable<string> activeNow, int limit, double now = 100.0)
        {
            return StrategyReservationPredicates.EvaluateActivation(index, id, now, activeNow, limit);
        }

        // ================================================================
        // Activation: the strategy's own committed activation
        // ================================================================

        [Fact]
        public void Activation_NoCommittedRows_Allowed()
        {
            var d = Activate(Index(), "A", new string[0], 1);
            Assert.False(d.Blocked);
        }

        [Fact]
        public void Activation_CommittedLaterActivationOfTheSameStrategy_Refused()
        {
            var d = Activate(Index(On(300.0, "A")), "A", new string[0], 5);

            Assert.Equal(StrategyActivationBlockKind.FutureActivation, d.Kind);
            Assert.Equal(300.0, d.Entry.UT);
            var text = StrategyReservationPredicates.ExplainActivation(d, null, Date);
            Assert.Equal("Activated on D300", text.Title);
            Assert.Equal("Activated on D300, blocked by timeline until then.", text.Body);
        }

        [Fact]
        public void Activation_CommittedActivationAtOrBeforeNow_IsHistory_Allowed()
        {
            Assert.False(Activate(Index(On(100.0, "A")), "A", new string[0], 5).Blocked);
            Assert.False(Activate(Index(On(50.0, "A")), "A", new string[0], 5).Blocked);
        }

        [Fact]
        public void Activation_RowOfAnUncommittedRecording_DoesNotReserve()
        {
            var d = Activate(Index(On(300.0, "A", Uncommitted), On(300.0, "B", Uncommitted)), "A", new string[0], 1);
            Assert.False(d.Blocked);
        }

        [Fact]
        public void Activation_FlightTaggedCommittedRow_NamesTheFlight()
        {
            var index = CommittedFutureIndex.Build(new[] { On(300.0, "A", Committed) },
                id => id == Committed, id => "Mun Lander 3", null);
            var text = StrategyReservationPredicates.ExplainActivation(Activate(index, "A", new string[0], 5), null, Date);
            // The flight name is not needed in the sentence; a flight-tagged row reads the same.
            Assert.Equal("Activated on D300, blocked by timeline until then.", text.Body);
        }

        // ================================================================
        // Activation: the slot peak
        // ================================================================

        [Fact]
        public void Activation_TakesTheSlotACommittedActivationNeeds_Refused()
        {
            var d = Activate(Index(On(200.0, "B")), "A", new string[0], 1);

            Assert.Equal(StrategyActivationBlockKind.SlotNeeded, d.Kind);
            Assert.Equal("B", d.Entry.Key);
            Assert.Equal(2, d.CountAtOverflow);
            Assert.Equal(1, d.LimitAtOverflow);
            var text = StrategyReservationPredicates.ExplainActivation(d, id => "Title of " + id, Date);
            Assert.Equal("Slot needed from D200", text.Title);
            Assert.Equal("Slot needed from D200 for 'Title of B', blocked by timeline.", text.Body);
        }

        [Fact]
        public void Activation_SlotStillFreeAtTheCommittedActivation_Allowed()
        {
            Assert.False(Activate(Index(On(200.0, "B")), "A", new string[0], 2).Blocked);
        }

        [Fact]
        public void Activation_ActiveNowStrategyWithNoCommittedEnd_CountsThroughout()
        {
            // C is active now and nothing committed ends it: A + C + B = 3 > 2 at UT 200.
            var d = Activate(Index(On(200.0, "B")), "A", new[] { "C" }, 2);
            Assert.Equal(StrategyActivationBlockKind.SlotNeeded, d.Kind);
        }

        [Fact]
        public void Activation_CommittedDeactivationBeforeTheCommittedActivation_FreesTheSlot()
        {
            var d = Activate(Index(Off(150.0, "C"), On(200.0, "B")), "A", new[] { "C" }, 2);
            Assert.False(d.Blocked);
        }

        [Fact]
        public void Activation_CommittedDeactivationAfterTheCommittedActivation_DoesNotFreeIt()
        {
            var d = Activate(Index(On(200.0, "B"), Off(250.0, "C")), "A", new[] { "C" }, 2);
            Assert.Equal(StrategyActivationBlockKind.SlotNeeded, d.Kind);
        }

        // A one-shot strategy (Bail-Out Grant, Sell-Out) switches itself off a frame after it
        // was switched on; both rows can carry one UT, captured on first, off second.
        [Fact]
        public void Activation_OneShotStrategyOnThenOffAtOneUt_HoldsNoSlotAfterwards()
        {
            GameAction on = On(200.0, "Bail"), off = Off(200.0, "Bail"), later = On(300.0, "B");
            on.CaptureSequence = on.Sequence = 1; off.CaptureSequence = off.Sequence = 2; later.CaptureSequence = later.Sequence = 3;
            // Two slots: A (now) and B (later) fit.
            var d = Activate(Index(on, off, later), "A", new string[0], 2);
            Assert.False(d.Blocked, "kind=" + d.Kind + " count=" + d.CountAtOverflow + " limit=" + d.LimitAtOverflow
                + " at=" + (d.Entry == null ? "-" : d.Entry.Key));
        }

        // The control: the same rows with the off one frame later are allowed.
        [Fact]
        public void Activation_OffOneFrameLater_Allowed()
        {
            Assert.False(Activate(Index(On(200.0, "Bail"), Off(200.02, "Bail"), On(300.0, "B")), "A", new string[0], 2).Blocked);
        }

        // At one UT with other strategies: what is switched off frees its slot first, then the
        // one-shot takes and frees one, then the activation that stays. The input order is mixed.
        [Fact]
        public void Activation_OneShotBesideOtherRowsAtOneUt_TakesOnlyItsOwnMoment()
        {
            GameAction on = On(200.0, "Bail"), off = Off(200.0, "Bail");
            on.CaptureSequence = on.Sequence = 1; off.CaptureSequence = off.Sequence = 2;
            Assert.False(Activate(Index(On(200.0, "A2"), off, On(200.0, "Z"), on, Off(200.0, "C")),
                "A", new[] { "C" }, 3).Blocked);
            Assert.Equal(StrategyActivationBlockKind.SlotNeeded,
                Activate(Index(On(200.0, "A2"), off, On(200.0, "Z"), on, Off(200.0, "C")),
                    "A", new[] { "C" }, 2).Kind);
        }

        // Switched off, then on again at one UT: it stays on and keeps its slot.
        [Fact]
        public void Activation_OffThenOnAtOneUt_KeepsTheSlot()
        {
            GameAction off = Off(200.0, "C"), on = On(200.0, "C");
            off.CaptureSequence = off.Sequence = 1; on.CaptureSequence = on.Sequence = 2;
            Assert.Equal(StrategyActivationBlockKind.SlotNeeded,
                Activate(Index(on, off, On(300.0, "B")), "A", new[] { "C" }, 2).Kind);
        }

        [Fact]
        public void Activation_SameUtDeactivationAndActivation_DeactivationFirst()
        {
            var d = Activate(Index(On(200.0, "B"), Off(200.0, "C")), "A", new[] { "C" }, 2);
            Assert.False(d.Blocked);
        }

        [Fact]
        public void Activation_CommittedAdministrationUpgradeBeforeTheActivation_RaisesTheLimit()
        {
            // Level 1 = 1 slot; a committed upgrade to level 2 (3 slots) lands first.
            Assert.False(Activate(Index(AdminUpgrade(150.0, 2), On(200.0, "B")), "A", new string[0], 1).Blocked);
            Assert.False(Activate(Index(AdminUpgrade(150.0, 2, "Administration"), On(200.0, "B")), "A", new string[0], 1).Blocked);
            // An upgrade after the activation does not help it.
            Assert.True(Activate(Index(On(200.0, "B"), AdminUpgrade(250.0, 2)), "A", new string[0], 1).Blocked);
        }

        // catches: a later level of an Administration building with its own number of levels
        // read with the limit of its 1..3 tier. Level 5 of 10 is tier 2 and holds 2 here.
        [Theory]
        [InlineData(2, true)]
        [InlineData(3, false)]
        public void Activation_ABuildingWithItsOwnLevels_IsAskedForThatLevel(int slotsAtThatLevel, bool blocked)
        {
            GameAction upgrade = AdminUpgrade(150.0, 2);
            upgrade.FacilityLevelIndex = 4;
            upgrade.FacilityLevelCount = 10;
            var decision = StrategyReservationPredicates.EvaluateActivation(
                Index(upgrade, On(200.0, "B"), On(210.0, "C")), "A", 100.0, new string[0], 1,
                tier => throw new InvalidOperationException(),
                slotsForOwnLevel: (level, count) => level == 4 && count == 10 ? slotsAtThatLevel : -1);
            Assert.Equal(blocked, decision.Blocked);
        }

        // catches: another answer than stock's table when the game cannot be asked.
        [Theory]
        [InlineData(0, 1)]
        [InlineData(4, 3)]
        [InlineData(9, 5)]
        public void SlotsForAnOwnLevel_WithoutTheGame_AreStocks(int level, int expected)
        {
            Assert.Equal(expected, StrategySlotLimits.ForOwnLevel(level, 10));
        }

        [Fact]
        public void Activation_OverflowOnlyNow_IsStocksOwnCheck_NotReported()
        {
            // Full now, nothing committed ahead: stock's own slot check refuses with its reason.
            Assert.False(Activate(Index(), "A", new[] { "C" }, 1).Blocked);
            Assert.False(Activate(Index(Off(300.0, "C")), "A", new[] { "C" }, 1).Blocked);
        }

        [Fact]
        public void Activation_TheEarliestOverflow_IsNamed()
        {
            var d = Activate(Index(On(200.0, "B"), On(260.0, "D")), "A", new string[0], 2);
            Assert.Equal("D", d.Entry.Key);
            var d2 = Activate(Index(On(200.0, "B"), On(260.0, "D")), "A", new string[0], 1);
            Assert.Equal("B", d2.Entry.Key);
        }

        // ================================================================
        // Deactivation (player path)
        // ================================================================

        [Fact]
        public void Deactivation_CommittedLaterDeactivation_Refused()
        {
            var index = Index(On(10.0, "A"), Off(300.0, "A"));
            Assert.True(StrategyReservationPredicates.IsDeactivationBlocked(index, "A", 100.0));
            var text = StrategyReservationPredicates.ExplainDeactivation(index, "A", 100.0, Date);
            Assert.Equal("Deactivated on D300", text.Title);
            Assert.Equal("Deactivated on D300, blocked by timeline until then.", text.Body);
        }

        [Fact]
        public void Deactivation_CommittedLaterReActivation_Refused()
        {
            var index = Index(On(10.0, "A"), On(300.0, "A"));
            Assert.True(StrategyReservationPredicates.IsDeactivationBlocked(index, "A", 100.0));
            var text = StrategyReservationPredicates.ExplainDeactivation(index, "A", 100.0, Date);
            Assert.Equal("Activated again on D300, blocked by timeline until then.", text.Body);
        }

        [Fact]
        public void Deactivation_NoLaterRowForThisStrategy_Allowed()
        {
            var index = Index(On(10.0, "A"), Off(50.0, "A"), On(60.0, "A"), Off(300.0, "B"), On(300.0, "C"));
            Assert.False(StrategyReservationPredicates.IsDeactivationBlocked(index, "A", 100.0));
        }

        [Fact]
        public void Deactivation_LiftsOnceTheClockPassesTheLastCommittedRow()
        {
            var index = Index(On(10.0, "A"), Off(300.0, "A"));
            Assert.True(StrategyReservationPredicates.IsDeactivationBlocked(index, "A", 299.0));
            Assert.False(StrategyReservationPredicates.IsDeactivationBlocked(index, "A", 300.0));
        }

        [Fact]
        public void Deactivation_TheEarliestLaterRowIsNamed()
        {
            var index = Index(On(10.0, "A"), Off(300.0, "A"), On(400.0, "A"));
            var next = StrategyReservationPredicates.FirstFutureRow(index, "A", 100.0);
            Assert.Equal(CommittedFutureKind.StrategyDeactivate, next.Kind);
            Assert.Equal(300.0, next.UT);
        }

        // ================================================================
        // The live gate: replay bypass, the dialog, and pairing
        // ================================================================

        [Fact]
        public void Gate_ReplayInProgress_RefusesNothing()
        {
            Ledger.AddAction(On(300.0, "A"));
            Ledger.AddAction(On(10.0, "B"));
            Ledger.AddAction(Off(300.0, "B"));
            GameStateRecorder.IsReplayingActions = true;

            ReservationText text;
            Assert.False(StrategyReservationGate.TryRefuseActivation("A", out text));
            Assert.False(StrategyReservationGate.TryRefuseDeactivation("B", out text));
            Assert.True(AdministrationButtonBackstopPatch.ShouldAllow("accept", false, "A", "A"));
            Assert.True(AdministrationButtonBackstopPatch.ShouldAllow("cancel", true, "B", "B"));
            Assert.Empty(dialogBodies);
            Assert.Contains(logLines, l => l.Contains("[StrategyReservation]") && l.Contains("replay in progress"));
        }

        [Fact]
        public void Gate_ActivationClickBackstop_ShowsTheSameTextAsTheStockReason()
        {
            Ledger.AddAction(On(300.0, "A"));

            ReservationText reason;
            Assert.True(StrategyReservationGate.TryRefuseActivation("A", out reason));
            Assert.False(AdministrationButtonBackstopPatch.ShouldAllow("accept", false, "A", "Unpaid Research"));

            Assert.Single(dialogBodies);
            Assert.Equal(reason.Body, dialogBodies[0]);
            Assert.Contains(logLines, l => l.Contains("[CommittedAction]")
                && l.Contains("Cannot activate \"Unpaid Research\""));
            Assert.Contains(logLines, l => l.Contains("[StrategyReservation]")
                && l.Contains("activation refused strategy=A") && l.Contains("kind=FutureActivation"));
        }

        [Fact]
        public void Gate_DeactivationClickBackstop_ShowsTheSameTextAsTheDescriptionReason()
        {
            Ledger.AddAction(On(10.0, "B"));
            Ledger.AddAction(Off(300.0, "B"));

            ReservationText reason;
            Assert.True(StrategyReservationGate.TryRefuseDeactivation("B", out reason));
            Assert.False(AdministrationButtonBackstopPatch.ShouldAllow("cancel", true, "B", "Aggressive Negotiations"));

            Assert.Single(dialogBodies);
            Assert.Equal(reason.Body, dialogBodies[0]);
            Assert.Contains(logLines, l => l.Contains("[CommittedAction]")
                && l.Contains("Cannot deactivate \"Aggressive Negotiations\""));
        }

        [Fact]
        public void Gate_BackstopOnlyActsOnTheMatchingButtonState()
        {
            Ledger.AddAction(On(300.0, "A"));
            Ledger.AddAction(On(10.0, "B"));
            Ledger.AddAction(Off(300.0, "B"));

            // Accept on an active strategy and Cancel on an inactive one are not our clicks.
            Assert.True(AdministrationButtonBackstopPatch.ShouldAllow("accept", true, "B", "B"));
            Assert.True(AdministrationButtonBackstopPatch.ShouldAllow("cancel", false, "A", "A"));
            Assert.True(AdministrationButtonBackstopPatch.ShouldAllow("somethingElse", false, "A", "A"));
            Assert.Empty(dialogBodies);
        }

        [Fact]
        public void Pairing_AdministrationReasonSet_EqualsTheClickBlockSet()
        {
            // A, D, I: committed later activations. B: active, committed later deactivation.
            // G: active, nothing committed ahead. C, E: free, but two slots are full and
            // the committed activation of I needs one. H: shares I's two tags, so with H
            // active stock's conflict rule would refuse I's committed activation.
            Ledger.AddAction(On(300.0, "A"));
            Ledger.AddAction(On(10.0, "B"));
            Ledger.AddAction(Off(350.0, "B"));
            Ledger.AddAction(On(400.0, "D"));
            Ledger.AddAction(On(20.0, "G"));
            Ledger.AddAction(On(200.0, "I"));
            // J: a committed later activation too, but stock's own CanBeActivated already
            // refuses it, so stock keeps its result and reason: neither marked nor blocked.
            Ledger.AddAction(On(500.0, "J"));
            var activeNow = new HashSet<string> { "B", "G" };
            StrategyReservationGate.ActiveStrategyIdsProviderForTesting = () => activeNow;
            StrategyReservationGate.SlotLimitProviderForTesting = () => 2;
            StrategyReservationGate.StockCanBeActivatedProviderForTesting = id => id != "J";
            StrategyReservationGate.StockStrategiesProviderForTesting = () => new List<StrategyTagInfo>
            {
                new StrategyTagInfo("H", new[] { "Basic", "A" }),
                new StrategyTagInfo("A", new[] { "tA" }),
                new StrategyTagInfo("B", new[] { "tB" }),
                new StrategyTagInfo("C", new[] { "tC" }),
                new StrategyTagInfo("D", new[] { "tD" }),
                new StrategyTagInfo("E", new[] { "tE" }),
                new StrategyTagInfo("G", new[] { "tG" }),
                new StrategyTagInfo("I", new[] { "Basic", "A" })
            };

            var marks = new List<string>();
            var blocks = new List<string>();
            foreach (string id in new[] { "A", "B", "C", "D", "E", "G", "H", "I", "J" })
            {
                bool isActive = activeNow.Contains(id);
                ReservationText text;
                bool marked = isActive
                    ? StrategyReservationGate.TryRefuseDeactivation(id, out text)
                    : StrategyReservationGate.TryRefuseActivation(id, out text);
                bool blocked = !AdministrationButtonBackstopPatch.ShouldAllow(
                    isActive ? "cancel" : "accept", isActive, id, id);
                if (marked) marks.Add(id);
                if (blocked) blocks.Add(id);
            }

            Assert.Equal(new[] { "A", "B", "C", "D", "E", "H", "I" }, marks);
            Assert.Equal(marks, blocks);
            Assert.Equal(7, dialogBodies.Count);
            Assert.Contains(logLines, l => l.Contains("activation refused strategy=H")
                && l.Contains("kind=ConflictsWithCommitted") && l.Contains("committedKey=I"));
        }

        // ================================================================
        // Stock-first precedence (GUI-28 finding F7, ruling 2026-09-25)
        // ================================================================

        [Fact]
        public void Precedence_StockAlreadyRefusesActivation_KeepsStocksResultAndReason()
        {
            Ledger.AddAction(On(300.0, "A"));
            StrategyReservationGate.StockCanBeActivatedProviderForTesting = id => false;

            ReservationText text;
            // The postfix passes stock's __result: false means Parsek leaves result and reason.
            Assert.False(StrategyReservationGate.TryRefuseActivation("A", false, out text));
            Assert.True(string.IsNullOrEmpty(text.Body));
            // The live-probing overload (census, look pass, backstop) reads the same verdict.
            Assert.False(StrategyReservationGate.TryRefuseActivation("A", out text));
            // The click is left to stock: no Parsek dialog.
            Assert.True(AdministrationButtonBackstopPatch.ShouldAllow("accept", false, "A", "A"));
            Assert.Empty(dialogBodies);
            Assert.Contains(logLines, l => l.Contains("[StrategyReservation]")
                && l.Contains("activation left to stock strategy=A"));
            Assert.DoesNotContain(logLines, l => l.Contains("activation refused strategy=A"));
        }

        // ---- stock refuses, a committed activation of THIS strategy is ahead (gap 2) ----

        private const string StockSlotsFull = "The Administration Building cannot support more than 1 active strategies.";

        [Fact]
        public void StockRefuses_CommittedActivationAhead_AppendsTheFactAfterStocksReason()
        {
            Ledger.AddAction(On(300.0, "A"));

            string reason = StrategyReservationGate.AppendCommittedActivationFact("A", StockSlotsFull);

            // Stock's reason first and unchanged, Parsek's fact on its own line after it.
            Assert.StartsWith(StockSlotsFull + "\n", reason);
            string fact = reason.Substring(StockSlotsFull.Length + 1);
            Assert.StartsWith("Activated on ", fact);
            Assert.DoesNotContain("\n", fact);
            Assert.True(reason.All(c => c < 128), "non-ASCII in: " + reason);
            // Stock's refusal stands: Parsek neither refuses nor raises a dialog of its own.
            ReservationText text;
            Assert.False(StrategyReservationGate.TryRefuseActivation("A", false, out text));
            Assert.Empty(dialogBodies);
            Assert.Contains(logLines, l => l.Contains("[StrategyReservation]")
                && l.Contains("activation refused by stock strategy=A")
                && l.Contains("committed activation fact appended"));
        }

        [Fact]
        public void StockRefuses_NoCommittedActivationOfThisStrategy_LeavesStocksReasonAlone()
        {
            // Only ANOTHER strategy's activation and a deactivation of this one are ahead.
            Ledger.AddAction(On(300.0, "B"));
            Ledger.AddAction(On(10.0, "A"));
            Ledger.AddAction(Off(400.0, "A"));

            Assert.Equal(StockSlotsFull, StrategyReservationGate.AppendCommittedActivationFact("A", StockSlotsFull));
            Assert.DoesNotContain(logLines, l => l.Contains("activation refused by stock strategy=A"));
        }

        [Fact]
        public void StockRefuses_CommittedActivationAlreadyPassed_LeavesStocksReasonAlone()
        {
            Ledger.AddAction(On(50.0, "A"));
            Assert.Equal(StockSlotsFull, StrategyReservationGate.AppendCommittedActivationFact("A", StockSlotsFull));
        }

        [Fact]
        public void StockRefuses_DuringReplay_LeavesStocksReasonAlone()
        {
            Ledger.AddAction(On(300.0, "A"));
            GameStateRecorder.IsReplayingActions = true;
            Assert.Equal(StockSlotsFull, StrategyReservationGate.AppendCommittedActivationFact("A", StockSlotsFull));
        }

        [Fact]
        public void AppendCommittedActivationToStockReason_IsPureAndIdempotent()
        {
            var entry = Index(On(300.0, "A")).FirstFuture(CommittedFutureKind.StrategyActivate, "A", 100.0);
            Assert.NotNull(entry);
            string once = StrategyReservationPredicates.AppendCommittedActivationToStockReason(StockSlotsFull, entry, Date);
            Assert.Equal(StockSlotsFull + "\n" + ReservationExplanation.StrategyActivation(entry, Date).Fact, once);
            Assert.Equal(once, StrategyReservationPredicates.AppendCommittedActivationToStockReason(once, entry, Date));
            Assert.Equal(StockSlotsFull, StrategyReservationPredicates.AppendCommittedActivationToStockReason(StockSlotsFull, null, Date));
            Assert.Equal(ReservationExplanation.StrategyActivation(entry, Date).Fact,
                StrategyReservationPredicates.AppendCommittedActivationToStockReason(null, entry, Date));
        }

        [Fact]
        public void AppendCommittedActivationToStockReason_LocalizesAKeyStockReasonBeforeAppending()
        {
            var entry = Index(On(300.0, "A")).FirstFuture(CommittedFutureKind.StrategyActivate, "A", 100.0);
            Assert.NotNull(entry);
            StockUiText.LocalizerForTesting = key => key == "#autoLOC_304827" ? StockSlotsFull : key;
            try
            {
                string composed = StrategyReservationPredicates.AppendCommittedActivationToStockReason(
                    "#autoLOC_304827", entry, Date);
                Assert.Equal(StockSlotsFull + "\n" + ReservationExplanation.StrategyActivation(entry, Date).Fact, composed);
            }
            finally
            {
                StockUiText.LocalizerForTesting = null;
            }
        }

        [Fact]
        public void Precedence_StockAllows_ParsekRefusesWithItsOwnReason()
        {
            Ledger.AddAction(On(300.0, "A"));

            ReservationText text;
            Assert.True(StrategyReservationGate.TryRefuseActivation("A", true, out text));
            Assert.StartsWith("Activated on ", text.Body);
            Assert.False(AdministrationButtonBackstopPatch.ShouldAllow("accept", false, "A", "A"));
            Assert.Single(dialogBodies);
        }

        /// <summary>
        /// The census case: 1 of 1 slots used, a committed activation of another strategy
        /// later. Stock's slot check refuses every inactive strategy itself; before the
        /// precedence rule Parsek's "a committed activation needs this slot" replaced stock's
        /// slot-full reason on all of them.
        /// </summary>
        [Fact]
        public void Precedence_SlotsFullNow_StocksSlotReasonStands_OnEveryInactiveStrategy()
        {
            Ledger.AddAction(On(10.0, "Appreciation"));
            Ledger.AddAction(Off(150.0, "Appreciation"));
            Ledger.AddAction(On(160.0, "Outsourced"));
            var activeNow = new HashSet<string> { "Appreciation" };
            StrategyReservationGate.ActiveStrategyIdsProviderForTesting = () => activeNow;
            StrategyReservationGate.SlotLimitProviderForTesting = () => 1;
            // Stock: the one slot is taken, so every inactive strategy is refused by stock.
            StrategyReservationGate.StockCanBeActivatedProviderForTesting = id => activeNow.Count < 1;

            foreach (string id in new[] { "Fundraising", "OpenSource", "Outsourced", "Patents" })
            {
                ReservationText text;
                Assert.False(StrategyReservationGate.TryRefuseActivation(id, false, out text));
                Assert.False(StrategyReservationGate.TryRefuseActivation(id, out text));
                Assert.True(AdministrationButtonBackstopPatch.ShouldAllow("accept", false, id, id));
            }
            Assert.Empty(dialogBodies);

            // Parsek's own reasons still exist behind stock's: with a free slot they apply.
            ReservationText own;
            Assert.True(StrategyReservationGate.TryRefuseActivation("Outsourced", true, out own));
            Assert.True(StrategyReservationGate.TryRefuseActivation("Fundraising", true, out own));
        }

        [Fact]
        public void Precedence_StockAlreadyRefusesDeactivation_KeepsStocksReason_AndTheClickIsStocks()
        {
            Ledger.AddAction(On(10.0, "B"));
            Ledger.AddAction(Off(300.0, "B"));
            StrategyReservationGate.StockCanBeDeactivatedProviderForTesting = id => false;

            ReservationText text;
            Assert.False(StrategyReservationGate.TryRefuseDeactivation("B", false, out text));
            Assert.False(StrategyReservationGate.TryRefuseDeactivation("B", out text));
            Assert.True(AdministrationButtonBackstopPatch.ShouldAllow("cancel", true, "B", "B"));
            Assert.Empty(dialogBodies);
            Assert.Contains(logLines, l => l.Contains("deactivation left to stock strategy=B"));

            Assert.True(StrategyReservationGate.TryRefuseDeactivation("B", true, out text));
        }

        // ================================================================
        // Administration Accept / Cancel greyed look (GUI-28 finding F1)
        // ================================================================

        [Theory]
        [InlineData(true, false, false, "Grey")]
        [InlineData(true, false, true, "None")]
        [InlineData(false, true, true, "RestoreStock")]
        [InlineData(false, false, true, "RestoreStock")]
        [InlineData(false, true, false, "None")]
        [InlineData(false, false, false, "None")]
        // A Parsek refusal on a button that is somehow still live is never greyed: a mark on a
        // live control misleads.
        [InlineData(true, true, false, "None")]
        [InlineData(true, true, true, "RestoreStock")]
        public void ButtonLook_Decision(bool parsekBlocked, bool interactable, bool greyed, string expected)
        {
            Assert.Equal(expected, StockUiAdministrationDecoration.DecideLook(parsekBlocked, interactable, greyed).ToString());
        }

        [Fact]
        public void ButtonLook_GreyUsesTheButtonsOwnDisabledColour_OrHalfAlphaWhenNeutral()
        {
            var stock = new UnityEngine.Color(0.2f, 0.8f, 0.4f, 1f);
            var unityDefaultDisabled = new UnityEngine.Color(0.784f, 0.784f, 0.784f, 0.502f);
            var g = StockUiAdministrationDecoration.GreyedColor(stock, unityDefaultDisabled);
            Assert.Equal(0.2 * 0.784, (double)g.r, 4);
            Assert.Equal(0.8 * 0.784, (double)g.g, 4);
            Assert.Equal(0.502, (double)g.a, 4);

            var neutral = StockUiAdministrationDecoration.GreyedColor(stock, UnityEngine.Color.white);
            Assert.Equal(0.2, (double)neutral.r, 4);
            Assert.Equal(0.5, (double)neutral.a, 4);
        }

        /// <summary>
        /// Leak proof: blocked selection -> grey; another blocked selection keeps the grey
        /// without re-capturing it as the stock colour; stock re-enables the button for an
        /// unblocked selection -> the exact original colour; further unblocked selections
        /// touch nothing.
        /// </summary>
        [Fact]
        public void ButtonLook_StepSequence_RestoresTheExactStockColour_AndNeverCapturesTheGrey()
        {
            var state = new StockUiAdministrationDecoration.ButtonLookState();
            var stock = new UnityEngine.Color(0.1f, 0.9f, 0.3f, 1f);
            var disabledTint = UnityEngine.Color.white;
            AdministrationButtonLookAction action;

            var grey = StockUiAdministrationDecoration.Step(state, true, false, stock, disabledTint, out action);
            Assert.Equal(AdministrationButtonLookAction.Grey, action);
            Assert.True(grey.HasValue);
            Assert.NotEqual(stock, grey.Value);

            var again = StockUiAdministrationDecoration.Step(state, true, false, grey.Value, disabledTint, out action);
            Assert.Equal(AdministrationButtonLookAction.None, action);
            Assert.False(again.HasValue);

            // Stock's SetSelectedStrategy re-enabled the button for an unblocked strategy.
            var restored = StockUiAdministrationDecoration.Step(state, false, true, grey.Value, disabledTint, out action);
            Assert.Equal(AdministrationButtonLookAction.RestoreStock, action);
            Assert.Equal(stock, restored.Value);
            Assert.False(state.Greyed);

            var idle = StockUiAdministrationDecoration.Step(state, false, true, stock, disabledTint, out action);
            Assert.Equal(AdministrationButtonLookAction.None, action);
            Assert.False(idle.HasValue);
        }

        [Fact]
        public void Target_Administration_UpdateStrategyStats_Resolves()
        {
            var m = AdministrationUpdateStrategyStatsPatch.ResolveTargetMethodForTesting();
            Assert.NotNull(m);
            Assert.Equal(typeof(Administration), m.DeclaringType);
            Assert.Empty(m.GetParameters());
        }

        [Fact]
        public void Target_Administration_ButtonMembersTheLookReads_Exist()
        {
            Assert.NotNull(typeof(KSP.UI.UIStateButton).GetProperty("Image"));
            Assert.NotNull(typeof(KSP.UI.UIStateButton).GetProperty("Button"));
            Assert.NotNull(typeof(KSP.UI.UIStateButton).GetMethod("Enable"));
        }

        // ================================================================
        // Stock's conflict rule (StrategySystem.HasConflictingActiveStrategies)
        // ================================================================

        private const string Appreciation = "AppreciationCampaignCfg";
        private const string Fundraising = "FundraisingCampaignCfg";
        private const string OpenSource = "OpenSourceTechProgramCfg";
        private const string Outsourced = "OutsourcedResearchCfg";
        private const string Aggressive = "AgressiveNegotiations";
        private const string Leadership = "LeadershipInitiative";

        /// <summary>Stock's 11 strategies in GameData/Squad/Strategies/Strategies.cfg order,
        /// with their groupTag values (KSP 1.12.5).</summary>
        private static List<StrategyTagInfo> StockList()
        {
            return new List<StrategyTagInfo>
            {
                new StrategyTagInfo(Appreciation, new[] { "Basic", "A" }),
                new StrategyTagInfo(Fundraising, new[] { "Basic", "A" }),
                new StrategyTagInfo(OpenSource, new[] { "Basic", "B" }),
                new StrategyTagInfo("UnpaidResearchProgramCfg", new[] { "Basic", "B" }),
                new StrategyTagInfo(Outsourced, new[] { "Basic", "C" }),
                new StrategyTagInfo("PatentsLicensingCfg", new[] { "Basic", "C" }),
                new StrategyTagInfo(Aggressive, new[] { "Misc", "D" }),
                new StrategyTagInfo("RecoveryTransponders", new[] { "Misc", "Recovery" }),
                new StrategyTagInfo("BailoutGrant", new[] { "Emergency", "A" }),
                new StrategyTagInfo("researchIPsellout", new[] { "Emergency", "A" }),
                new StrategyTagInfo(Leadership, new[] { "Misc", "D" })
            };
        }

        private static bool StockConflict(string candidate, params string[] active)
        {
            var list = StockList();
            var tags = list.First(x => x.Id == candidate).Tags;
            return StrategyReservationPredicates.StockHasConflictingActiveStrategies(
                list, new HashSet<string>(active), tags);
        }

        [Fact]
        public void StockConflict_MirrorsTheStockIl_HandTracedCases()
        {
            Assert.False(StockConflict(Fundraising));
            // One active shares a tag -> threshold 2; the first strategy carries both tags.
            Assert.True(StockConflict(Fundraising, Appreciation));
            Assert.False(StockConflict(OpenSource, Appreciation));
            // Two active share a tag -> threshold 1; any tag in the first two strategies.
            Assert.True(StockConflict(Outsourced, Appreciation, OpenSource));
        }

        /// <summary>
        /// Stock indexes its FULL strategy list with the active list's positions, so it
        /// inspects the first activeCount strategies in list order, active or not. Pinned
        /// here because the predicate must answer what stock answers, quirk included.
        /// </summary>
        [Fact]
        public void StockConflict_KeepsStocksIndexQuirk()
        {
            // Only Open Source is active, yet Fundraising is refused: the window reads
            // Appreciation (list position 0, inactive), which carries both of its tags.
            Assert.True(StockConflict(Fundraising, OpenSource));
            // Aggressive Negotiations and Leadership Initiative share both tags, but the
            // window reads Appreciation instead of Aggressive, so stock allows the pair.
            Assert.False(StockConflict(Leadership, Aggressive));
        }

        [Fact]
        public void Activation_WouldMakeStockRefuseACommittedActivation_Refused()
        {
            var d = StrategyReservationPredicates.EvaluateActivation(
                Index(On(200.0, Fundraising)), Appreciation, 100.0, new string[0], 5,
                stockStrategies: StockList());

            Assert.Equal(StrategyActivationBlockKind.ConflictsWithCommitted, d.Kind);
            Assert.Equal(Fundraising, d.Entry.Key);
            Assert.Null(d.ConflictEnd);
            var text = StrategyReservationPredicates.ExplainActivation(d, id => "Fundraising Campaign", Date);
            Assert.Equal("Conflicts with 'Fundraising Campaign'", text.Title);
            Assert.Equal("Conflicts with 'Fundraising Campaign' from D200, blocked by timeline.", text.Body);
        }

        [Fact]
        public void Activation_Conflict_NamesTheCommittedEndWhenThereIsOne()
        {
            var d = StrategyReservationPredicates.EvaluateActivation(
                Index(On(200.0, Fundraising), Off(300.0, Fundraising)), Appreciation, 100.0, new string[0], 5,
                stockStrategies: StockList());
            Assert.Equal(300.0, d.ConflictEnd.UT);
            var text = StrategyReservationPredicates.ExplainActivation(d, id => "Fundraising Campaign", Date);
            Assert.Equal("Conflicts with 'Fundraising Campaign' from D200 until D300, blocked by timeline.", text.Body);
        }

        [Fact]
        public void Activation_Conflict_OnlyWhileTheCandidateIsStillActive()
        {
            // A committed deactivation of the candidate before the committed activation:
            // no overlap, no conflict.
            var d = StrategyReservationPredicates.EvaluateActivation(
                Index(Off(150.0, Appreciation), On(200.0, Fundraising)), Appreciation, 100.0, new string[0], 5,
                stockStrategies: StockList());
            Assert.False(d.Blocked);
        }

        [Fact]
        public void Activation_NoStockConflict_Allowed()
        {
            var d = StrategyReservationPredicates.EvaluateActivation(
                Index(On(200.0, Fundraising)), Aggressive, 100.0, new string[0], 5,
                stockStrategies: StockList());
            Assert.False(d.Blocked);
        }

        [Fact]
        public void Activation_ConflictTheTimelineAlreadyHasWithoutTheCandidate_IsNotBlamedOnIt()
        {
            // Appreciation is active now and already makes Fundraising's committed activation
            // conflict; activating Patents Licensing changes nothing about that.
            var d = StrategyReservationPredicates.EvaluateActivation(
                Index(On(200.0, Fundraising)), "PatentsLicensingCfg", 100.0, new[] { Appreciation }, 5,
                stockStrategies: StockList());
            Assert.NotEqual(StrategyActivationBlockKind.ConflictsWithCommitted, d.Kind);
        }

        [Fact]
        public void Activation_NoStockList_SkipsTheConflictBranch()
        {
            var d = StrategyReservationPredicates.EvaluateActivation(
                Index(On(200.0, Fundraising)), Appreciation, 100.0, new string[0], 5);
            Assert.False(d.Blocked);
        }

        [Fact]
        public void Plan_LedgerConflictingPair_ActivatesBoth_WarnsOnce_DoesNotThrash()
        {
            var known = new HashSet<string>(StockList().Select(x => x.Id));
            var stock = new HashSet<string>();
            var ledger = LedgerSet((Appreciation, 50.0), (Fundraising, 60.0));

            var first = StrategyStatePatcher.ComputePlan(ledger, id => true, stock, known, 100.0,
                stockStrategies: StockList());
            Assert.Equal(new[] { Appreciation, Fundraising }, first.ToActivate);
            Assert.Equal(new[] { Appreciation, Fundraising }, first.Conflicting);
            Assert.True(StrategyStatePatcher.ReportConflicts(first));

            foreach (var id in first.ToActivate) stock.Add(id);
            var second = StrategyStatePatcher.ComputePlan(ledger, id => true, stock, known, 100.0,
                stockStrategies: StockList());
            Assert.False(second.HasChanges);
            Assert.Equal(first.Conflicting, second.Conflicting);
            Assert.False(StrategyStatePatcher.ReportConflicts(second));

            Assert.Single(logLines.Where(l => l.Contains("[WARN][KspStatePatcher]")
                && l.Contains("conflict rule would not allow")));
            Assert.Contains("conflicting=2", StrategyStatePatcher.DescribePlan(second));
        }

        // ================================================================
        // State patch: the ledger -> stock diff
        // ================================================================

        private static Dictionary<string, double> LedgerSet(params (string id, double ut)[] rows)
        {
            var d = new Dictionary<string, double>(StringComparer.Ordinal);
            foreach (var r in rows) d[r.id] = r.ut;
            return d;
        }

        [Fact]
        public void Plan_LedgerActiveStockInactive_ActivatesWithoutACharge()
        {
            var plan = StrategyStatePatcher.ComputePlan(
                LedgerSet(("A", 50.0)), id => true, new HashSet<string>(), new HashSet<string> { "A", "B" }, 100.0);

            Assert.Equal(new[] { "A" }, plan.ToActivate);
            Assert.Empty(plan.ToDeactivate);
            Assert.True(plan.HasChanges);
        }

        [Fact]
        public void Plan_StockActiveLedgerInactive_ManagedIsDeactivated_UnmanagedLeftAlone()
        {
            var plan = StrategyStatePatcher.ComputePlan(
                LedgerSet(), id => id == "A", new HashSet<string> { "A", "Legacy" },
                new HashSet<string> { "A", "Legacy" }, 100.0);

            Assert.Equal(new[] { "A" }, plan.ToDeactivate);
            Assert.Equal(new[] { "Legacy" }, plan.Unmanaged);
            Assert.Empty(plan.ToActivate);
        }

        [Fact]
        public void Plan_AlreadyMatching_IsANoOp_AndApplyingAPlanIsIdempotent()
        {
            var known = new HashSet<string> { "A", "B", "C" };
            var stock = new HashSet<string> { "B" };
            var ledger = LedgerSet(("A", 50.0), ("C", 60.0));
            var first = StrategyStatePatcher.ComputePlan(ledger, id => true, stock, known, 100.0);
            Assert.Equal(new[] { "A", "C" }, first.ToActivate);
            Assert.Equal(new[] { "B" }, first.ToDeactivate);

            foreach (var id in first.ToDeactivate) stock.Remove(id);
            foreach (var id in first.ToActivate) stock.Add(id);
            var second = StrategyStatePatcher.ComputePlan(ledger, id => true, stock, known, 100.0);

            Assert.False(second.HasChanges);
            Assert.Equal(2, second.Matching);
        }

        [Fact]
        public void Plan_ActivationDatedAfterNow_Waits()
        {
            // A walk that ran past now (no current-UT cutoff) must not switch it on early.
            var plan = StrategyStatePatcher.ComputePlan(
                LedgerSet(("A", 300.0)), id => true, new HashSet<string>(), new HashSet<string> { "A" }, 100.0);
            Assert.Empty(plan.ToActivate);
            Assert.Equal(new[] { "A" }, plan.FutureDated);
        }

        [Fact]
        public void Plan_CommittedDeactivationStillAhead_LeavesItOn()
        {
            var plan = StrategyStatePatcher.ComputePlan(
                LedgerSet(), id => true, new HashSet<string> { "A" }, new HashSet<string> { "A" }, 100.0,
                hasFutureDeactivation: id => id == "A");
            Assert.Empty(plan.ToDeactivate);
            Assert.Equal(new[] { "A" }, plan.FutureDeactivation);
        }

        [Fact]
        public void Plan_LedgerActiveStrategyStockDoesNotList_IsReportedMissing()
        {
            var plan = StrategyStatePatcher.ComputePlan(
                LedgerSet(("Gone", 50.0)), id => true, new HashSet<string>(), new HashSet<string> { "A" }, 100.0);
            Assert.Empty(plan.ToActivate);
            Assert.Equal(new[] { "Gone" }, plan.MissingInStock);
            Assert.Contains("missingInStock=1", StrategyStatePatcher.DescribePlan(plan));
        }

        /// <summary>
        /// The walk feeds the plan: a committed activation before now is switched on, a
        /// committed deactivation before now switches it off.
        /// </summary>
        [Fact]
        public void Plan_FromACutoffWalk_MatchesTheCommittedTimelineAtNow()
        {
            var strategies = new StrategiesModule();
            modules.Register(strategies, RecalculationModuleSet.ModuleTier.Strategy);
            var rows = new List<GameAction> { On(10.0, "A"), On(20.0, "B"), Off(60.0, "B"), On(300.0, "C") };

            RecalculationEngine.Recalculate(modules, rows, 100.0);
            var plan = PlanFromModule(strategies, new HashSet<string> { "B" }, 100.0);

            Assert.Equal(new[] { "A" }, plan.ToActivate);
            Assert.Equal(new[] { "B" }, plan.ToDeactivate);
            Assert.Empty(plan.FutureDated); // C is not walked at a cutoff of 100
        }

        /// <summary>
        /// Stock auto-expiry cannot loop with the state patch. KSPCF's StrategyDuration fix
        /// expires a strategy through <c>Strategy.Deactivate()</c>, which
        /// <c>StrategyDeactivatePatch</c> captures as a StrategyDeactivate row; the walk then
        /// has it inactive and the plan leaves stock's expired strategy off. Even when that
        /// row is missing (a flight-tagged expiry whose recording was discarded) the plan
        /// re-activates once, and the re-expiry's captured row settles it.
        /// </summary>
        [Fact]
        public void Plan_StockAutoExpiry_IsNotUndone_AndCannotLoop()
        {
            var strategies = new StrategiesModule();
            modules.Register(strategies, RecalculationModuleSet.ModuleTier.Strategy);
            var rows = new List<GameAction> { On(10.0, "A") };
            var stock = new HashSet<string>(); // KSPCF expired A at UT 110

            // The captured expiry row is in the ledger: nothing to do.
            rows.Add(Off(110.0, "A"));
            RecalculationEngine.Recalculate(modules, rows, 120.0);
            Assert.False(PlanFromModule(strategies, stock, 120.0).HasChanges);

            // The expiry row was lost: one re-activation, then the re-expiry's row settles it.
            rows.RemoveAt(rows.Count - 1);
            RecalculationEngine.Recalculate(modules, rows, 120.0);
            var once = PlanFromModule(strategies, stock, 120.0);
            Assert.Equal(new[] { "A" }, once.ToActivate);
            rows.Add(Off(120.0, "A"));
            RecalculationEngine.Recalculate(modules, rows, 121.0);
            Assert.False(PlanFromModule(strategies, stock, 121.0).HasChanges);
        }

        private static StrategyStatePatchPlan PlanFromModule(StrategiesModule strategies, HashSet<string> stock, double now)
        {
            var ledger = new Dictionary<string, double>(StringComparer.Ordinal);
            foreach (var id in strategies.GetActiveStrategyIds())
            {
                StrategiesModule.StrategyState state;
                Assert.True(strategies.TryGetActiveStrategy(id, out state));
                ledger[id] = state.ActivateUT;
            }
            // The managed set the live patch snapshots (StrategiesModule.GetManagedStrategyIds).
            var managed = new HashSet<string>(strategies.GetManagedStrategyIds(), StringComparer.Ordinal);
            return StrategyStatePatcher.ComputePlan(ledger, managed.Contains, stock,
                new HashSet<string> { "A", "B", "C" }, now);
        }

        // ================================================================
        // State patch: stock loads its strategy list a frame late
        // ================================================================

        [Fact]
        public void StockList_EmptyInstanceIsNotLoaded_NullIsNoSystem()
        {
            Assert.Equal(StockStrategyListState.NoSystem, StrategyStatePatcher.ClassifyStockList(false, 0));
            Assert.Equal(StockStrategyListState.NotLoaded, StrategyStatePatcher.ClassifyStockList(true, 0));
            Assert.Equal(StockStrategyListState.Loaded, StrategyStatePatcher.ClassifyStockList(true, 11));
        }

        [Fact]
        public void StockList_NotLoaded_DefersOnlyInCareer()
        {
            Assert.True(StrategyStatePatcher.ShouldDeferUntilStockLoad(StockStrategyListState.NotLoaded, true));
            // Stock's module can load after Parsek's in the same pass: Instance is null then.
            Assert.True(StrategyStatePatcher.ShouldDeferUntilStockLoad(StockStrategyListState.NoSystem, true));
            Assert.False(StrategyStatePatcher.ShouldDeferUntilStockLoad(StockStrategyListState.NotLoaded, false));
            Assert.False(StrategyStatePatcher.ShouldDeferUntilStockLoad(StockStrategyListState.NoSystem, false));
            Assert.False(StrategyStatePatcher.ShouldDeferUntilStockLoad(StockStrategyListState.Loaded, true));
        }

        [Fact]
        public void DeferredPatch_TriggerDecision()
        {
            object requested = new object();
            object other = new object();
            Assert.Equal(DeferredStrategyPatchDecision.NoPending,
                StrategyStatePatcher.DecideDeferredPatch(false, null, requested, "s", "s", 11));
            Assert.Equal(DeferredStrategyPatchDecision.Run,
                StrategyStatePatcher.DecideDeferredPatch(true, requested, requested, "s", "s", 11));
            // Requested before stock's module existed: the first instance of this save runs it.
            Assert.Equal(DeferredStrategyPatchDecision.Run,
                StrategyStatePatcher.DecideDeferredPatch(true, null, other, "s", "s", 11));
            // A scene change replaced the instance, or another save loaded.
            Assert.Equal(DeferredStrategyPatchDecision.Stale,
                StrategyStatePatcher.DecideDeferredPatch(true, requested, other, "s", "s", 11));
            Assert.Equal(DeferredStrategyPatchDecision.Stale,
                StrategyStatePatcher.DecideDeferredPatch(true, null, other, "s", "t", 11));
            Assert.Equal(DeferredStrategyPatchDecision.StillEmpty,
                StrategyStatePatcher.DecideDeferredPatch(true, requested, requested, "s", "s", 0));
        }

        [Fact]
        public void DeferredPatch_StockLoadWithNothingPending_IsANoOp()
        {
            StrategyStatePatcher.OnStockStrategiesLoaded(null);
            Assert.False(StrategyStatePatcher.HasPendingPatch);
            Assert.DoesNotContain(logLines, l => l.Contains("PatchStrategies"));
        }

        [Fact]
        public void DeferredPatch_ANewRecalculationDropsTheWaitingRequest()
        {
            StrategyStatePatcher.SetPendingPatchForTesting(new LedgerStrategySnapshot(), null, "save");
            Assert.True(StrategyStatePatcher.HasPendingPatch);

            LedgerOrchestrator.RecalculateAndPatch();

            // The headless recalc finds no StrategySystem and no Career game, so it does
            // not re-request one.
            Assert.False(StrategyStatePatcher.HasPendingPatch);
            Assert.Contains(logLines, l => l.Contains("[KspStatePatcher]")
                && l.Contains("pending patch dropped (new-recalc)"));
        }

        [Fact]
        public void DeferredPatch_CancelIsLoggedOnlyWhenSomethingWasWaiting()
        {
            StrategyStatePatcher.CancelPendingPatch("idle");
            Assert.DoesNotContain(logLines, l => l.Contains("pending patch dropped"));
            StrategyStatePatcher.SetPendingPatchForTesting(new LedgerStrategySnapshot(), null, "save");
            StrategyStatePatcher.CancelPendingPatch("scene");
            Assert.False(StrategyStatePatcher.HasPendingPatch);
            Assert.Contains(logLines, l => l.Contains("pending patch dropped (scene)"));
        }

        [Fact]
        public void DeferredPatch_SnapshotCopiesTheWalkState()
        {
            var strategies = new StrategiesModule();
            modules.Register(strategies, RecalculationModuleSet.ModuleTier.Strategy);
            RecalculationEngine.Recalculate(modules, new List<GameAction>
            {
                On(10.0, "A", commitment: 0.5f), On(20.0, "B"), Off(30.0, "B")
            }, 100.0);

            var snapshot = LedgerStrategySnapshot.From(strategies);
            RecalculationEngine.Recalculate(modules, new List<GameAction>(), 100.0);

            Assert.Equal(new[] { "A" }, snapshot.ActivateUT.Keys.ToArray());
            Assert.Equal(10.0, snapshot.ActivateUT["A"]);
            Assert.Equal(0.5f, snapshot.Factor["A"]);
            Assert.True(snapshot.Managed.SetEquals(new[] { "A", "B" }));
            Assert.Empty(strategies.GetActiveStrategyIds());
        }

        [Fact]
        public void Target_StockLoadStrategies_IsThePrivateListFiller()
        {
            var m = StrategySystemLoadStrategiesPatch.ResolveTargetMethodForTesting();
            Assert.NotNull(m);
            Assert.Equal(typeof(Strategies.StrategySystem), m.DeclaringType);
            Assert.True(m.IsPrivate);
            Assert.Equal(typeof(List<ConfigNode>), m.GetParameters().Single().ParameterType);
        }

        [Fact]
        public void ActivationNode_IsInvariantUnderACommaCulture()
        {
            var prior = Thread.CurrentThread.CurrentCulture;
            try
            {
                Thread.CurrentThread.CurrentCulture = new CultureInfo("de-DE");
                var node = StrategyStatePatcher.BuildActivationNode("A", 1234.5, 0.25f);
                Assert.Equal("A", node.GetValue("name"));
                Assert.Equal("1234.5", node.GetValue("date"));
                Assert.Equal("0.25", node.GetValue("factor"));
                Assert.Empty(node.GetNodes("EFFECT"));
            }
            finally
            {
                Thread.CurrentThread.CurrentCulture = prior;
            }
        }

        [Fact]
        public void PatchStrategies_NullModule_SkipsAndLogs()
        {
            StrategyStatePatcher.PatchStrategies(null);
            Assert.Contains(logLines, l => l.Contains("[KspStatePatcher]") && l.Contains("PatchStrategies: null StrategiesModule"));
        }

        // ================================================================
        // Patch targets and the player-path-only design
        // ================================================================

        [Fact]
        public void Target_CanBeActivated_IsTheOutStringOverload()
        {
            var m = StrategyCanBeActivatedPatch.ResolveTargetMethodForTesting();
            Assert.NotNull(m);
            Assert.Equal(typeof(Strategies.Strategy), m.DeclaringType);
            var p = m.GetParameters();
            Assert.Single(p);
            Assert.Equal("reason", p[0].Name);
            Assert.True(p[0].IsOut);
        }

        [Fact]
        public void Target_Administration_SetSelectedStrategy_AndItsDescriptionWriter()
        {
            var m = AdministrationSetSelectedStrategyPatch.ResolveTargetMethodForTesting();
            Assert.NotNull(m);
            Assert.Equal(typeof(Administration), m.DeclaringType);
            Assert.Equal("wrapper", m.GetParameters().Single().Name);
            Assert.NotNull(AdministrationSetSelectedStrategyPatch.ResolveDescriptionMethodForTesting());
            Assert.NotNull(typeof(Administration).GetField("btnAcceptCancel"));
            Assert.NotNull(typeof(Administration).GetProperty("SelectedWrapper"));
        }

        [Fact]
        public void Target_Administration_BtnInputAccept_TakesState()
        {
            var m = AdministrationButtonBackstopPatch.ResolveTargetMethodForTesting();
            Assert.NotNull(m);
            Assert.Equal(typeof(Administration), m.DeclaringType);
            Assert.Equal("state", m.GetParameters().Single().Name);
        }

        [Fact]
        public void Target_StatePatch_UsesLoadAndThePrivateActiveFlag()
        {
            Assert.NotNull(typeof(Strategies.Strategy).GetMethod("Load", new[] { typeof(ConfigNode) }));
            Assert.NotNull(typeof(Strategies.Strategy).GetMethod("Unregister", Type.EmptyTypes));
            var field = typeof(Strategies.Strategy).GetField("isActive", BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.NotNull(field);
            Assert.Equal(typeof(bool), field.FieldType);
        }

        /// <summary>
        /// Stock auto-expiry is NOT blocked. With KSPCommunityFixes' StrategyDuration fix
        /// (installed in the dev and harness instances; without it expiry is dead code),
        /// <c>Strategy.Update()</c> expires through <c>Deactivate()</c>, gated on
        /// <c>CanBeDeactivated</c>. No Parsek patch may target <c>CanBeDeactivated</c>, and
        /// the only patch on <c>Deactivate()</c> is the capture postfix: the refusal lives on
        /// the Administration player path only. The <c>Update()</c> prefix only lets a
        /// deactivation the committed timeline already made land at its committed UT, with
        /// no capture (StrategyExpiryReplayTests); every other expiry is stock's own.
        /// </summary>
        [Fact]
        public void AutoExpiry_NoParsekPatchCanRefuseAStockDeactivation()
        {
            var targets = new List<(Type patchType, MethodBase target)>();
            foreach (var t in typeof(ParsekHarmony).Assembly.GetTypes())
            {
                var attrs = t.GetCustomAttributes(typeof(HarmonyPatch), false).Cast<HarmonyPatch>().ToList();
                if (attrs.Count == 0) continue;
                var declaring = attrs.Select(a => a.info.declaringType).FirstOrDefault(x => x != null);
                var name = attrs.Select(a => a.info.methodName).FirstOrDefault(x => x != null);
                if (declaring != null && name != null)
                {
                    foreach (var m in declaring.GetMethods(BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)
                        .Where(m => m.Name == name))
                        targets.Add((t, m));
                }
                var resolve = t.GetMethod("ResolveTargetMethodForTesting", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
                if (resolve != null && resolve.GetParameters().Length == 0)
                {
                    var m = resolve.Invoke(null, null) as MethodBase;
                    if (m != null) targets.Add((t, m));
                }
            }

            Assert.DoesNotContain(targets, x => x.target.DeclaringType == typeof(Strategies.Strategy)
                && x.target.Name == "CanBeDeactivated");
            var onDeactivate = targets.Where(x => x.target.DeclaringType == typeof(Strategies.Strategy)
                && x.target.Name == "Deactivate").ToList();
            Assert.Single(onDeactivate);
            Assert.Equal(typeof(StrategyDeactivatePatch), onDeactivate[0].patchType);
            Assert.Null(typeof(StrategyDeactivatePatch).GetMethod("Prefix",
                BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public));
            // The activation block sits on CanBeActivated, which Update() never calls.
            Assert.Contains(targets, x => x.patchType == typeof(StrategyCanBeActivatedPatch)
                && x.target.Name == "CanBeActivated");
        }

        /// <summary>
        /// The S1 hole the verification cell pins in the walk (a second activation of the
        /// same strategy overwrites and charges the setup cost again) is closed at the stock
        /// control: once the committed activation is ahead, the player's activation is
        /// refused, so the walk never sees the duplicate row.
        /// </summary>
        [Fact]
        public void S1_DuplicateActivation_IsRefusedAtTheStockControl()
        {
            Ledger.AddAction(On(300.0, "UnpaidResearch"));
            ReservationText text;
            Assert.True(StrategyReservationGate.TryRefuseActivation("UnpaidResearch", out text));
            Assert.Contains("Activated on", text.Body);
        }
    }
}
