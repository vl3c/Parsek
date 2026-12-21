using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Parsek.Patches;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Owner ruling 2026-12-06, extended from facility upgrades (todo
    /// FACILITY-UPGRADE-EARLIER-THAN-COMMITTED) to tech research, part purchase and part
    /// upgrade purchase: after a rewind the player may buy an item earlier than the timeline
    /// does, paid from free money (or science) now, when the later committed row is numbered,
    /// whatever it costs (a later free row does not block paying earlier, owner ruling
    /// 2026-12-06 23:32); the purchase state rule then leaves the later row not counted. A row
    /// with no capture number still holds the control. Each cell drives the predicate
    /// the stock control and its backstop read, then the walk over the same rows with the
    /// early purchase added, and the note the control carries instead of a block reason.
    /// </summary>
    [Collection("Sequential")]
    public class PurchaseEarlierThanCommittedTests : IDisposable
    {
        private const double Year = 1000.0;
        private const string Node = "basicRocketry";
        private const string Pod = "mk1pod.v2";
        private const string Wheel = "ReactionWheelTorqueUpgrade";
        private const string Vab = "SpaceCenter/VehicleAssemblyBuilding";

        private static readonly Func<double, string> Fmt =
            ut => "D" + ((long)(ut / 100.0)).ToString(CultureInfo.InvariantCulture);

        private readonly RecalculationModuleSet modules = new RecalculationModuleSet();
        private readonly List<string> logLines = new List<string>();

        public PurchaseEarlierThanCommittedTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = false;
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            GameStateStore.SuppressLogging = true;
            GameStateStore.ResetForTesting();
            LedgerOrchestrator.ResetForTesting();
            CommittedFutureIndexCache.ResetForTesting();
            KspStatePatcher.SuppressUnityCallsForTesting = true;
        }

        public void Dispose()
        {
            CommittedFutureIndexCache.ResetForTesting();
            LedgerOrchestrator.ResetForTesting();
            KspStatePatcher.ResetForTesting();
            GameStateStore.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        // ================================================================
        // Helpers
        // ================================================================

        private sealed class Walk
        {
            internal readonly MilestonesModule Milestones = new MilestonesModule();
            internal readonly ContractsModule Contracts = new ContractsModule();
            internal readonly ScienceModule Science = new ScienceModule();
            internal readonly FundsModule Funds = new FundsModule();
            internal readonly ReputationModule Rep = new ReputationModule();
            internal readonly FacilitiesModule Facilities = new FacilitiesModule();
        }

        private Walk WalkTo(List<GameAction> actions, double? cutoff = null)
        {
            modules.Clear();
            var w = new Walk();
            modules.Register(w.Milestones, RecalculationModuleSet.ModuleTier.FirstTier);
            modules.Register(w.Contracts, RecalculationModuleSet.ModuleTier.FirstTier);
            modules.Register(w.Science, RecalculationModuleSet.ModuleTier.FirstTier);
            modules.Register(w.Funds, RecalculationModuleSet.ModuleTier.SecondTier);
            modules.Register(w.Rep, RecalculationModuleSet.ModuleTier.SecondTier);
            modules.Register(w.Facilities, RecalculationModuleSet.ModuleTier.Facilities);
            RecalculationEngine.Recalculate(modules, actions, cutoff);
            return w;
        }

        private static List<GameAction> Seeds(float funds, float science, float rep = 0f)
        {
            return new List<GameAction>
            {
                new GameAction { UT = 0, Type = GameActionType.FundsInitial, InitialFunds = funds },
                new GameAction { UT = 0, Type = GameActionType.ScienceInitial, InitialScience = science },
                new GameAction { UT = 0, Type = GameActionType.ReputationInitial, InitialReputation = rep },
            };
        }

        private static GameAction Tech(double ut, long cseq, float cost) => new GameAction
        {
            UT = ut, CaptureSequence = cseq, Type = GameActionType.ScienceSpending, NodeId = Node, Cost = cost
        };

        private static GameAction Part(double ut, long cseq, float cost) => new GameAction
        {
            UT = ut, CaptureSequence = cseq, Type = GameActionType.FundsSpending,
            FundsSpendingSource = FundsSpendingSource.Other, DedupKey = Pod, FundsSpent = cost
        };

        private static GameAction PartUpgrade(double ut, long cseq, float cost) => new GameAction
        {
            UT = ut, CaptureSequence = cseq, Type = GameActionType.FundsSpending,
            FundsSpendingSource = FundsSpendingSource.PartUpgrade, DedupKey = Wheel, FundsSpent = cost
        };

        private static CommittedFutureIndex IndexOf(List<GameAction> ledger) =>
            CommittedFutureIndex.Build(ledger, id => true, id => null, null);

        // ================================================================
        // The predicate
        // ================================================================

        [Theory]
        [InlineData(11L, false)]
        [InlineData(1L, false)]
        [InlineData(0L, true)]
        [InlineData(CaptureSequence.Unsequenced, true)]
        public void HoldsEarlierPurchase_OnlyAnUnnumberedRowHolds(long cseq, bool holds)
        {
            Assert.Equal(holds, StockUiReservationPredicates.HoldsEarlierPurchase(cseq));
        }

        // catches: a free later row still holding (owner ruling 2026-12-06 23:32), read through
        // the entry overload the controls use.
        [Theory]
        [InlineData(11L, 40f, false)]
        [InlineData(11L, 0f, false)]
        [InlineData(0L, 0f, true)]
        [InlineData(CaptureSequence.Unsequenced, 40f, true)]
        public void HoldsEarlierPurchase_OverAnEntry_ReadsTheCaptureNumberAlone(long cseq, float cost, bool holds)
        {
            var e = new CommittedFutureEntry(CommittedFutureKind.TechResearch, Node, 4 * Year, null, null,
                amount: cost, captureSequence: cseq);
            Assert.Equal(holds, StockUiReservationPredicates.HoldsEarlierPurchase(e));
            Assert.Equal(!(cost > 0f), StockUiReservationPredicates.IsFreeOnTimeline(e));
        }

        // ================================================================
        // Tech research
        // ================================================================

        // catches: the old research block on a numbered paid row, and a walk that charges both
        // the early research and the old row.
        [Fact]
        public void Tech_ResearchedEarly_IsAllowed_ChargedOnce_AndTheOldRowIsNotCounted()
        {
            var ledger = Seeds(0f, 100f);
            var committed = Tech(4 * Year, 11, 40f);
            ledger.Add(committed);

            var index = IndexOf(ledger);
            Assert.False(StockUiReservationPredicates.IsTechResearchBlocked(index, Node, 1 * Year));
            Assert.Equal("Researched on D40 on timeline. You can research earlier: the later research is then not charged.",
                StockUiReservationPredicates.NoteTech(index, Node, 1 * Year, Fmt));
            // Free science now: 100 - 40 reserved for the old row = 60, enough for 40, so the
            // science check on the allowed path (TechResearchPatch.IsScienceShort) lets it through.
            double free = WalkTo(ledger, 1 * Year).Science.GetAvailableScience();
            Assert.Equal(60.0, free, 3);
            Assert.False(TechResearchPatch.IsTimelineScienceShortage(40.0, free, 100.0));

            var early = Tech(1 * Year, 20, 40f);
            ledger.Add(early);
            var w = WalkTo(ledger);
            Assert.True(early.Effective);
            Assert.False(committed.Effective);
            Assert.Equal(GameActionNotCountedReason.PurchaseAlreadyOwned, committed.NotCountedReason);
            Assert.Equal(60.0, w.Science.GetRunningScience(), 3);
            Assert.Contains(logLines, l => l.Contains("Spending not charged: tech '" + Node + "' is already researched"));
            Assert.Equal(60.0, WalkTo(ledger, 1 * Year).Science.GetRunningScience(), 3);
            Assert.Equal(60.0, WalkTo(ledger, 4 * Year - 1).Science.GetRunningScience(), 3);

            // The owned row leaves the index (purchase rows the walk owns are not indexed), so
            // nothing is named for it any more.
            index = IndexOf(ledger);
            Assert.Null(StockUiReservationPredicates.NoteTech(index, Node, 2 * Year, Fmt));
            Assert.False(StockUiReservationPredicates.IsTechResearchBlocked(index, Node, 2 * Year));
        }

        // catches: the science reserved for the later research paying for the early one.
        [Fact]
        public void Tech_TheScienceReservedForTheOldResearch_IsNotFreeScienceNow()
        {
            var ledger = Seeds(0f, 100f);
            ledger.Add(Tech(4 * Year, 11, 60f));

            Assert.False(StockUiReservationPredicates.IsTechResearchBlocked(IndexOf(ledger), Node, 1 * Year));
            double free = WalkTo(ledger, 1 * Year).Science.GetAvailableScience();
            Assert.Equal(40.0, free, 3);
            // The live pool covers 60, the free science does not: the click is refused by the
            // science check (and the Research button greys over the same predicate).
            Assert.True(TechResearchPatch.IsTimelineScienceShortage(60.0, free, 100.0));
        }

        [Theory]
        [InlineData(0L, 40f)]
        [InlineData(CaptureSequence.Unsequenced, 40f)]
        [InlineData(0L, 0f)]
        public void Tech_AnUnnumberedRowAhead_HoldsTheResearch(long cseq, float cost)
        {
            var ledger = Seeds(0f, 100f);
            ledger.Add(Tech(4 * Year, cseq, cost));
            var index = IndexOf(ledger);

            Assert.True(StockUiReservationPredicates.IsTechResearchBlocked(index, Node, 1 * Year));
            Assert.Null(StockUiReservationPredicates.NoteTech(index, Node, 1 * Year, Fmt));
            Assert.Equal("Researched on D40, blocked by timeline until then.",
                StockUiReservationPredicates.ExplainTech(index, Node, 1 * Year, Fmt).Body);
            var d = StockUiDecorationQuery.ForRnD(index, 1 * Year, new[] { Node }, Fmt).Single();
            Assert.True(d.Marked && d.Blocked);
            Assert.Null(d.Note);
        }

        // catches: a free later research still holding the node (owner ruling 2026-12-06
        // 23:32: "having the freedom to pay for it earlier is more valuable"), a note that
        // says the free row "is then not charged", and a walk that charges the free row or
        // gives back the early price.
        [Fact]
        public void Tech_AFreeNumberedRowAhead_IsAllowedEarlier_WithTheFreeNote_AndTheEarlyPriceStaysPaid()
        {
            var ledger = Seeds(0f, 100f);
            var committed = Tech(4 * Year, 11, 0f);
            ledger.Add(committed);
            var index = IndexOf(ledger);

            Assert.False(StockUiReservationPredicates.IsTechResearchBlocked(index, Node, 1 * Year));
            Assert.Equal("Researched on D40 on timeline at no cost. You can research earlier, but you pay for it now.",
                StockUiReservationPredicates.NoteTech(index, Node, 1 * Year, Fmt));
            var d = StockUiDecorationQuery.ForRnD(index, 1 * Year, new[] { Node }, Fmt).Single();
            Assert.False(d.Marked || d.Blocked);
            Assert.Equal("Researched on D40 on timeline at no cost. You can research earlier, but you pay for it now.", d.Note);
            Assert.Equal(100.0, WalkTo(ledger, 1 * Year).Science.GetAvailableScience(), 3);

            var early = Tech(1 * Year, 20, 45f);
            ledger.Add(early);
            WalkTo(ledger);
            Assert.True(early.Effective);
            Assert.False(committed.Effective);
            Assert.Equal(GameActionNotCountedReason.PurchaseAlreadyOwned, committed.NotCountedReason);
            Assert.Equal(100.0, WalkTo(ledger, 1 * Year - 1).Science.GetRunningScience(), 3);
            foreach (double at in new[] { 1 * Year, 4 * Year - 1, 4 * Year, 10 * Year })
                Assert.Equal(55.0, WalkTo(ledger, at).Science.GetRunningScience(), 3);
            Assert.Equal(55.0, WalkTo(ledger).Science.GetRunningScience(), 3);
        }

        [Fact]
        public void Tech_AFreeRowBesideAPaidOne_NoLongerHolds_TheNoteNamesTheFirstRow_AndBothGoUncounted()
        {
            var ledger = Seeds(0f, 100f);
            var paid = Tech(3 * Year, 11, 40f);
            var free = Tech(4 * Year, 12, 0f);
            ledger.Add(paid);
            ledger.Add(free);
            var index = IndexOf(ledger);

            Assert.False(StockUiReservationPredicates.IsTechResearchBlocked(index, Node, 1 * Year));
            Assert.Equal("Researched on D30 on timeline. You can research earlier: the later research is then not charged.",
                StockUiReservationPredicates.NoteTech(index, Node, 1 * Year, Fmt));
            // Past the paid row, the free one is the first left: the free variant.
            Assert.Equal("Researched on D40 on timeline at no cost. You can research earlier, but you pay for it now.",
                StockUiReservationPredicates.NoteTech(index, Node, 3.5 * Year, Fmt));

            var early = Tech(1 * Year, 20, 40f);
            ledger.Add(early);
            var w = WalkTo(ledger);
            Assert.True(early.Effective);
            Assert.Equal(GameActionNotCountedReason.PurchaseAlreadyOwned, paid.NotCountedReason);
            Assert.Equal(GameActionNotCountedReason.PurchaseAlreadyOwned, free.NotCountedReason);
            Assert.Equal(60.0, w.Science.GetRunningScience(), 3);
        }

        [Fact]
        public void Tech_ASecondRewindToBeforeTheEarlyResearch_NamesTheEarlyRowOnly()
        {
            var ledger = Seeds(0f, 100f);
            var committed = Tech(4 * Year, 11, 40f);
            var early = Tech(1 * Year, 20, 40f);
            ledger.Add(committed);
            ledger.Add(early);

            double now = 0.5 * Year;
            var index = IndexOf(ledger);
            Assert.False(StockUiReservationPredicates.IsTechResearchBlocked(index, Node, now));
            var left = StockUiReservationPredicates.PurchasesLeftToPurchaseRule(
                index, CommittedFutureKind.TechResearch, Node, now);
            Assert.Single(left);
            Assert.Equal(1 * Year, left[0].UT);
            Assert.Equal("Researched on D10 on timeline. You can research earlier: the later research is then not charged.",
                StockUiReservationPredicates.NoteTech(index, Node, now, Fmt));

            Assert.Equal(100.0, WalkTo(ledger, now).Science.GetRunningScience(), 3);
            Assert.Equal(60.0, WalkTo(ledger, 1 * Year).Science.GetRunningScience(), 3);
            WalkTo(ledger);
            Assert.True(early.Effective);
            Assert.Equal(GameActionNotCountedReason.PurchaseAlreadyOwned, committed.NotCountedReason);
        }

        [Fact]
        public void Tech_ANeverRewoundCareer_IsUnchanged()
        {
            var ledger = Seeds(0f, 100f);
            var committed = Tech(4 * Year, 11, 40f);
            ledger.Add(committed);

            Assert.Empty(PurchaseStateRule.CollectAlreadyOwned(ledger));
            var w = WalkTo(ledger);
            Assert.True(committed.Effective);
            Assert.Equal(60.0, w.Science.GetRunningScience(), 3);
            Assert.False(StockUiReservationPredicates.IsTechResearchBlocked(IndexOf(ledger), Node, 5 * Year));
            Assert.Null(StockUiReservationPredicates.NoteTech(IndexOf(ledger), Node, 5 * Year, Fmt));
        }

        [Fact]
        public void Tech_TheAllowLine_IsInfoWithTheRowLeftToTheRule()
        {
            Ledger.AddAction(Tech(4 * Year, 11, 40f));
            CommittedFutureIndexCache.NowUtProviderForTesting = () => 1 * Year;

            Assert.False(TechResearchPatch.TryBlockCommittedTech(Node, "Basic Rocketry"));
            TechResearchPatch.LogAllowed(Node, "Basic Rocketry", "ResearchTech");
            Assert.Contains(logLines, l => l.Contains("[INFO][TechResearchPatch]")
                && l.Contains("Allowing tech research: '" + Node + "' (Basic Rocketry) path=ResearchTech")
                && l.Contains("1 committed future row(s) left to the purchase state rule")
                && l.Contains("first ut=4000 cseq=") && l.Contains("cost=40.0")
                && l.Contains("the later row is not charged") && l.Contains("laterRowFree=false"));
        }

        // catches: one research click logging the Info allow line twice (stock's ResearchTech
        // runs UnlockTech inside the same click; the UnlockTech backstop logs Verbose).
        [Fact]
        public void Tech_TheAllowLine_IsInfoOnceAClick_TheUnlockTechBackstopIsVerbose_AndAFreeRowSaysSo()
        {
            Ledger.AddAction(Tech(4 * Year, 11, 0f));
            CommittedFutureIndexCache.NowUtProviderForTesting = () => 1 * Year;

            TechResearchPatch.LogAllowed(Node, "Basic Rocketry", TechResearchPatch.ResearchTechPath);
            TechResearchPatch.LogAllowed(Node, "Basic Rocketry", "UnlockTech");
            Assert.Single(logLines, l => l.Contains("[INFO][TechResearchPatch]") && l.Contains("Allowing tech research"));
            Assert.Contains(logLines, l => l.Contains("[INFO][TechResearchPatch]")
                && l.Contains("path=ResearchTech") && l.Contains("cost=0.0") && l.Contains("laterRowFree=true"));
            Assert.Contains(logLines, l => l.Contains("[VERBOSE][TechResearchPatch]")
                && l.Contains("Allowing tech research: '" + Node + "' (Basic Rocketry) path=UnlockTech")
                && l.Contains("laterRowFree=true"));
        }

        [Fact]
        public void Tech_TheAllowLine_WithNoRowAhead_StaysTheVerboseLine()
        {
            CommittedFutureIndexCache.NowUtProviderForTesting = () => 1 * Year;
            TechResearchPatch.LogAllowed(Node, "Basic Rocketry", "UnlockTech");
            Assert.DoesNotContain(logLines, l => l.Contains("[INFO][TechResearchPatch]"));
            Assert.Contains(logLines, l => l.Contains("[TechResearchPatch]")
                && l.Contains("Allowing tech research: '" + Node + "'") && l.Contains("no committed future row"));
        }

        // The R&D node tooltip and side panel show the note only on a node the player can
        // research now: not blocked, not researched, not faded, and not refused by the
        // science check (the refusal text wins).
        [Theory]
        [InlineData(false, "n", false, false, false, true)]
        [InlineData(true, "n", false, false, false, false)]
        [InlineData(false, null, false, false, false, false)]
        [InlineData(false, "", false, false, false, false)]
        [InlineData(false, "n", true, false, false, false)]
        [InlineData(false, "n", false, true, false, false)]
        [InlineData(false, "n", false, false, true, false)]
        public void ShowsResearchNote_OnlyOnAResearchableNodeTheScienceCheckLetsThrough(
            bool blocked, string note, bool researched, bool faded, bool scienceShort, bool shows)
        {
            Assert.Equal(shows, StockUiRnDDecoration.ShowsResearchNote(blocked, note, researched, faded, scienceShort));
        }

        // ================================================================
        // Part purchase
        // ================================================================

        [Fact]
        public void Part_BoughtEarly_IsAllowed_WithTheNote_ChargedOnce_AndTheOldRowIsNotCounted()
        {
            var ledger = Seeds(10000f, 0f);
            var committed = Part(4 * Year, 11, 1600f);
            ledger.Add(committed);
            var index = IndexOf(ledger);

            Assert.False(StockUiReservationPredicates.IsPartPurchaseBlocked(index, Pod, 1 * Year, false, false));
            var d = StockUiPartPurchase.Decide(index, Pod, 1 * Year, false, false, Fmt);
            Assert.False(d.Blocked);
            Assert.Null(d.Why);
            Assert.Equal("Purchased on D40 on timeline. You can purchase earlier: the later purchase is then not charged.",
                d.Note);
            // Purchased in stock or bypass on: no note (nothing to buy).
            Assert.Null(StockUiPartPurchase.Decide(index, Pod, 1 * Year, false, true, Fmt).Note);
            Assert.Null(StockUiPartPurchase.Decide(index, Pod, 1 * Year, true, false, Fmt).Note);
            // Free funds now: 10000 - 1600 reserved for the old row.
            Assert.Equal(8400.0, WalkTo(ledger, 1 * Year).Funds.GetAvailableFunds(), 3);

            var early = Part(1 * Year, 20, 1600f);
            ledger.Add(early);
            var w = WalkTo(ledger);
            Assert.True(early.Effective);
            Assert.False(committed.Effective);
            Assert.Equal(GameActionNotCountedReason.PurchaseAlreadyOwned, committed.NotCountedReason);
            Assert.Equal(8400.0, w.Funds.GetRunningBalance(), 3);
            Assert.Equal(8400.0, WalkTo(ledger, 4 * Year - 1).Funds.GetRunningBalance(), 3);
        }

        // catches: R&D purchase-all buying a part with a committed purchase ahead (nothing
        // checks the whole click against the free funds, so it stays conservative).
        [Fact]
        public void Part_PurchaseAll_StillSkipsAPartTheSinglePurchaseAllows_WithItsOwnText()
        {
            var ledger = Seeds(10000f, 0f);
            ledger.Add(Part(4 * Year, 11, 1600f));
            var index = IndexOf(ledger);

            Assert.True(StockUiReservationPredicates.IsPartPurchaseSkippedInPurchaseAll(index, Pod, 1 * Year, false, false));
            Assert.False(StockUiReservationPredicates.IsPartPurchaseSkippedInPurchaseAll(index, Pod, 1 * Year, true, false));
            Assert.False(StockUiReservationPredicates.IsPartPurchaseSkippedInPurchaseAll(index, Pod, 1 * Year, false, true));
            Assert.False(StockUiReservationPredicates.IsPartPurchaseSkippedInPurchaseAll(index, Pod, 5 * Year, false, false));

            var d = StockUiPartPurchase.LayerPurchaseAll(
                StockUiPartPurchase.Decide(index, Pod, 1 * Year, false, false, Fmt), index, 1 * Year, false, false, Fmt);
            Assert.True(d.Blocked);
            Assert.Null(d.Note);
            Assert.Equal("Purchased on D40 on timeline, buy it on its own to purchase it earlier.", d.Why);
            Assert.Equal("Purchased on D40", d.Title);
            Assert.Equal(4 * Year, d.UT);

            // A part with no committed purchase ahead is left alone.
            var free = StockUiPartPurchase.Decide(index, "free.part", 1 * Year, false, false, Fmt);
            Assert.False(StockUiPartPurchase.LayerPurchaseAll(free, index, 1 * Year, false, false, Fmt).Blocked);
        }

        [Theory]
        [InlineData(0L, 1600f)]
        [InlineData(CaptureSequence.Unsequenced, 1600f)]
        [InlineData(0L, 0f)]
        public void Part_AnUnnumberedRowAhead_HoldsThePurchase(long cseq, float cost)
        {
            var ledger = Seeds(10000f, 0f);
            ledger.Add(Part(4 * Year, cseq, cost));
            var index = IndexOf(ledger);

            Assert.True(StockUiReservationPredicates.IsPartPurchaseBlocked(index, Pod, 1 * Year, false, false));
            var d = StockUiPartPurchase.Decide(index, Pod, 1 * Year, false, false, Fmt);
            Assert.True(d.Blocked);
            Assert.Null(d.Note);
            Assert.Equal("Purchased on D40, blocked by timeline until then.", d.Why);
        }

        // catches: an identical part the timeline gets free with a paid sibling still holding
        // the single purchase (owner ruling 2026-12-06 23:32), and a walk that charges it again.
        [Fact]
        public void Part_AFreeNumberedRowAhead_IsAllowedEarlier_WithTheFreeNote_AndTheEarlyPriceStaysPaid()
        {
            var ledger = Seeds(10000f, 0f);
            var committed = Part(4 * Year, 11, 0f);
            ledger.Add(committed);
            var index = IndexOf(ledger);

            Assert.False(StockUiReservationPredicates.IsPartPurchaseBlocked(index, Pod, 1 * Year, false, false));
            var d = StockUiPartPurchase.Decide(index, Pod, 1 * Year, false, false, Fmt);
            Assert.False(d.Blocked);
            Assert.Equal("Purchased on D40 on timeline at no cost. You can purchase earlier, but you pay for it now.", d.Note);
            // Purchase-all stays conservative: any committed purchase ahead is skipped.
            Assert.True(StockUiReservationPredicates.IsPartPurchaseSkippedInPurchaseAll(index, Pod, 1 * Year, false, false));

            var early = Part(1 * Year, 20, 1600f);
            ledger.Add(early);
            WalkTo(ledger);
            Assert.True(early.Effective);
            Assert.Equal(GameActionNotCountedReason.PurchaseAlreadyOwned, committed.NotCountedReason);
            Assert.Equal(10000.0, WalkTo(ledger, 1 * Year - 1).Funds.GetRunningBalance(), 3);
            foreach (double at in new[] { 1 * Year, 4 * Year - 1, 4 * Year, 10 * Year })
                Assert.Equal(8400.0, WalkTo(ledger, at).Funds.GetRunningBalance(), 3);
        }

        // catches: the funds click check's refusal and the note both shown (the refusal wins).
        [Fact]
        public void Part_TheReserveRefusal_ClearsTheNote()
        {
            var ledger = Seeds(10000f, 0f);
            ledger.Add(Part(4 * Year, 11, 1600f));
            var d = StockUiPartPurchase.Decide(IndexOf(ledger), Pod, 1 * Year, false, false, Fmt);
            Assert.NotNull(d.Note);

            var kept = StockUiPartPurchase.LayerReserve(d, new PurchaseRefusal { Refused = false });
            Assert.NotNull(kept.Note);
            var refused = StockUiPartPurchase.LayerReserve(d, new PurchaseRefusal
            {
                Refused = true, Pool = StockPool.Funds, Cost = 1600, Charged = 1600, Spendable = 100
            });
            Assert.True(refused.Blocked);
            Assert.Null(refused.Note);
            Assert.StartsWith(ReservationExplanation.ClickReserve().Body, refused.Why);
        }

        [Fact]
        public void Part_ASecondRewind_NamesTheEarlyRowOnly_AndANeverRewoundCareerIsUnchanged()
        {
            var ledger = Seeds(10000f, 0f);
            var committed = Part(4 * Year, 11, 1600f);
            ledger.Add(committed);
            Assert.Empty(PurchaseStateRule.CollectAlreadyOwned(ledger));
            Assert.Equal(8400.0, WalkTo(ledger).Funds.GetRunningBalance(), 3);
            Assert.True(committed.Effective);

            ledger.Add(Part(1 * Year, 20, 1600f));
            var index = IndexOf(ledger);
            Assert.Equal("Purchased on D10 on timeline. You can purchase earlier: the later purchase is then not charged.",
                StockUiReservationPredicates.NotePartPurchase(index, Pod, 0.5 * Year, Fmt));
            Assert.Equal(10000.0, WalkTo(ledger, 0.5 * Year).Funds.GetRunningBalance(), 3);
            Assert.Equal(8400.0, WalkTo(ledger).Funds.GetRunningBalance(), 3);
        }

        // ================================================================
        // Part upgrade purchase
        // ================================================================

        [Fact]
        public void PartUpgrade_BoughtEarly_IsAllowed_WithTheNote_ChargedOnce_AndTheOldRowIsNotCounted()
        {
            var ledger = Seeds(10000f, 0f);
            var committed = PartUpgrade(4 * Year, 11, 4000f);
            ledger.Add(committed);
            var index = IndexOf(ledger);

            Assert.False(StockUiReservationPredicates.IsPartUpgradePurchaseBlocked(index, Wheel, 1 * Year, false, false));
            var d = StockUiPartUpgradePurchase.Decide(index, Wheel, 1 * Year, false, false, Fmt);
            Assert.False(d.Blocked);
            Assert.Equal("Purchased on D40 on timeline. You can purchase earlier: the later purchase is then not charged.",
                d.Note);
            Assert.Null(StockUiPartUpgradePurchase.Decide(index, Wheel, 1 * Year, false, true, Fmt).Note);

            var early = PartUpgrade(1 * Year, 20, 4000f);
            ledger.Add(early);
            var w = WalkTo(ledger);
            Assert.True(early.Effective);
            Assert.Equal(GameActionNotCountedReason.PurchaseAlreadyOwned, committed.NotCountedReason);
            Assert.Equal(6000.0, w.Funds.GetRunningBalance(), 3);
        }

        [Theory]
        [InlineData(0L, 4000f)]
        [InlineData(CaptureSequence.Unsequenced, 4000f)]
        [InlineData(0L, 0f)]
        public void PartUpgrade_AnUnnumberedRowAhead_HoldsThePurchase(long cseq, float cost)
        {
            var ledger = Seeds(10000f, 0f);
            ledger.Add(PartUpgrade(4 * Year, cseq, cost));
            var index = IndexOf(ledger);

            Assert.True(StockUiReservationPredicates.IsPartUpgradePurchaseBlocked(index, Wheel, 1 * Year, false, false));
            var d = StockUiPartUpgradePurchase.Decide(index, Wheel, 1 * Year, false, false, Fmt);
            Assert.True(d.Blocked);
            Assert.Null(d.Note);
            Assert.Equal("Purchased on D40, blocked by timeline until then.", d.Why);
        }

        [Fact]
        public void PartUpgrade_AFreeNumberedRowAhead_IsAllowedEarlier_WithTheFreeNote_AndTheEarlyPriceStaysPaid()
        {
            var ledger = Seeds(10000f, 0f);
            var committed = PartUpgrade(4 * Year, 11, 0f);
            ledger.Add(committed);
            var index = IndexOf(ledger);

            Assert.False(StockUiReservationPredicates.IsPartUpgradePurchaseBlocked(index, Wheel, 1 * Year, false, false));
            Assert.Equal("Purchased on D40 on timeline at no cost. You can purchase earlier, but you pay for it now.",
                StockUiPartUpgradePurchase.Decide(index, Wheel, 1 * Year, false, false, Fmt).Note);

            var early = PartUpgrade(1 * Year, 20, 4000f);
            ledger.Add(early);
            WalkTo(ledger);
            Assert.True(early.Effective);
            Assert.Equal(GameActionNotCountedReason.PurchaseAlreadyOwned, committed.NotCountedReason);
            foreach (double at in new[] { 1 * Year, 4 * Year, 10 * Year })
                Assert.Equal(6000.0, WalkTo(ledger, at).Funds.GetRunningBalance(), 3);
        }

        [Fact]
        public void PartUpgrade_TheReserveRefusal_ClearsTheNote()
        {
            var ledger = Seeds(10000f, 0f);
            ledger.Add(PartUpgrade(4 * Year, 11, 4000f));
            var d = StockUiPartUpgradePurchase.Decide(IndexOf(ledger), Wheel, 1 * Year, false, false, Fmt);
            Assert.NotNull(d.Note);
            var refused = StockUiPartUpgradePurchase.LayerReserve(d, new PurchaseRefusal
            {
                Refused = true, Pool = StockPool.Funds, Cost = 4000, Charged = 4000, Spendable = 100
            });
            Assert.True(refused.Blocked);
            Assert.Null(refused.Note);
        }

        // ================================================================
        // The click reservation layer and the note line
        // ================================================================

        [Fact]
        public void ClickReservation_LayerPurchase_ARefusalClearsTheNote_AnAllowedClickKeepsIt()
        {
            var d = new StockUiDecoration { Screen = StockUiScreen.FacilityMenu, Tab = "Upgrade", Id = Vab, Note = "n" };
            var kept = ClickReservationGate.LayerPurchase(d, new PurchaseRefusal { Refused = false });
            Assert.Equal("n", kept.Note);
            Assert.False(kept.Marked);

            var refused = ClickReservationGate.LayerPurchase(d, new PurchaseRefusal
            {
                Refused = true, Pool = StockPool.Funds, Cost = 150000, Charged = 150000, Spendable = 50000
            });
            Assert.True(refused.Marked && refused.Blocked);
            Assert.Equal(StockUiDecorationKind.ContractReserve, refused.Kind);
            Assert.Null(refused.Note);
        }

        // catches: the note logged on the decorate verb, which the GUI mirror would read as a
        // mark with no block.
        [Fact]
        public void FormatNoteLine_UsesItsOwnVerb()
        {
            var d = new StockUiDecoration { Screen = StockUiScreen.RnD, Tab = "Tech", Id = Node, Note = "Researched on D40 on timeline." };
            string line = StockUiDecorationQuery.FormatNoteLine(d);
            Assert.Equal("note screen=RnD tab=Tech item=" + Node + " note=\"Researched on D40 on timeline.\"", line);
            Assert.DoesNotContain("decorate", line);
            Assert.Equal("note screen=RnD tab=Tech item=<none> note=\"\"",
                StockUiDecorationQuery.FormatNoteLine(new StockUiDecoration { Screen = StockUiScreen.RnD, Tab = "Tech" }));
        }

        // ================================================================
        // The Timeline row hover: not counted, not named
        // ================================================================

        private static TimelineEntry Entry(GameAction a, bool effective = true) =>
            new TimelineEntry { UT = a.UT, Action = a, Source = TimelineSource.GameAction, IsEffective = effective };

        [Fact]
        public void TimelineHover_ANumberedRowNamesNoHold_FreeOrPaid_AnUnnumberedOneDoes_ANotCountedOneNamesNothing()
        {
            var paid = Tech(4 * Year, 11, 40f);
            var ledger = Seeds(0f, 100f);
            ledger.Add(paid);
            var index = IndexOf(ledger);
            Assert.Null(ReservationExplanation.ForTimelineRow(Entry(paid), index, 1 * Year, Fmt));

            var free = Tech(4 * Year, 11, 0f);
            ledger = Seeds(0f, 100f);
            ledger.Add(free);
            index = IndexOf(ledger);
            Assert.Null(ReservationExplanation.ForTimelineRow(Entry(free), index, 1 * Year, Fmt));

            var unnumbered = Tech(4 * Year, CaptureSequence.Unsequenced, 0f);
            ledger = Seeds(0f, 100f);
            ledger.Add(unnumbered);
            index = IndexOf(ledger);
            Assert.Equal("Holds Research in R&D until D40.",
                ReservationExplanation.ForTimelineRow(Entry(unnumbered), index, 1 * Year, Fmt));
            Assert.Null(ReservationExplanation.ForTimelineRow(Entry(unnumbered, effective: false), index, 1 * Year, Fmt));

            // A part row: the key's block alone does not name it, the row itself must hold.
            var paidPart = Part(4 * Year, 11, 1600f);
            Assert.Null(ReservationExplanation.ForTimelineRow(Entry(paidPart), index, 1 * Year, Fmt,
                partPurchaseBlocked: k => true));
            var freePart = Part(4 * Year, 11, 0f);
            Assert.Null(ReservationExplanation.ForTimelineRow(Entry(freePart), index, 1 * Year, Fmt,
                partPurchaseBlocked: k => true));
            var unnumberedPart = Part(4 * Year, CaptureSequence.Unsequenced, 1600f);
            Assert.Equal("Holds Purchase for this part until D40.",
                ReservationExplanation.ForTimelineRow(Entry(unnumberedPart), index, 1 * Year, Fmt,
                    partPurchaseBlocked: k => true));
            var paidUpgrade = PartUpgrade(4 * Year, 11, 4000f);
            Assert.Null(ReservationExplanation.ForTimelineRow(Entry(paidUpgrade), index, 1 * Year, Fmt,
                upgradePurchaseBlocked: k => true));
        }

        // Part C: an upgrade row the walk does not count (owned by an earlier upgrade) drops
        // its "Holds ..." line, though it still holds the Rebuild.
        [Fact]
        public void TimelineHover_AnOwnedUpgradeRow_NamesNothing_ThoughItStillHoldsTheRebuild()
        {
            var ledger = Seeds(500000f, 0f);
            var committed = new GameAction
            {
                UT = 4 * Year, CaptureSequence = 11, Type = GameActionType.FacilityUpgrade,
                FacilityId = Vab, ToLevel = 2, FacilityCost = 150000f
            };
            ledger.Add(committed);
            ledger.Add(new GameAction
            {
                UT = 1 * Year, CaptureSequence = 20, Type = GameActionType.FacilityUpgrade,
                FacilityId = Vab, ToLevel = 2, FacilityCost = 150000f
            });
            WalkTo(ledger);
            Assert.False(committed.Effective);
            var index = IndexOf(ledger);

            Assert.Null(ReservationExplanation.ForTimelineRow(Entry(committed, effective: false), index, 2 * Year, Fmt));
            Assert.True(StockUiReservationPredicates.IsFacilityRebuildBlocked(index, Vab, null, 2 * Year));
            Assert.Equal(0, StockUiReservationPredicates.FacilityUpgradesLeftToPurchaseRule(index, Vab, 2 * Year));
            Assert.Null(StockUiReservationPredicates.NoteFacilityUpgrade(index, Vab, null, 2 * Year, Fmt));
            // Counted, the same row would name the Rebuild.
            Assert.Equal("Holds Rebuild on this facility until D40.",
                ReservationExplanation.ForTimelineRow(Entry(committed), index, 2 * Year, Fmt));
        }

        // ================================================================
        // Conversion legs
        // ================================================================

        // A strategy leg on a facility upgrade (AgressiveNegotiations' reputation Add under
        // StructureConstruction) names the upgrade as its cause: the scope around
        // SpaceCenterBuilding.UpgradeFacility opens one keyed by the facility id. So when the
        // upgrade is bought earlier, the old upgrade is not counted and its leg goes with it;
        // the early upgrade's own leg is charged once (todo
        // FACILITY-UPGRADE-EARLY-STRATEGY-LEG-CHARGED, formerly a known-gap cell).
        [Fact]
        public void FacilityUpgradeBoughtEarly_ItsStrategyLeg_FollowsTheOldUpgradeUncounted()
        {
            string cause = new ConversionCause
            {
                Type = GameActionType.FacilityUpgrade, SourcePool = StockPool.Funds, Key = Vab
            }.Format();
            GameAction committed, oldLeg, newLeg;
            var ledger = EarlyUpgradeWithLegs(cause, out committed, out oldLeg, out newLeg);

            WalkTo(ledger);
            Assert.Equal(GameActionNotCountedReason.PurchaseAlreadyOwned, committed.NotCountedReason);
            Assert.True(ConversionLegBinding.IsCausedLeg(oldLeg));
            Assert.True(ConversionCause.IsCauseType(GameActionType.FacilityUpgrade));
            Assert.False(oldLeg.Effective);
            Assert.Equal(GameActionNotCountedReason.ConversionCauseNotCounted, oldLeg.NotCountedReason);
            Assert.Equal(0f, oldLeg.ConversionShare);
            Assert.True(newLeg.Effective);
            Assert.Equal(1f, newLeg.ConversionShare);
        }

        // A leg recorded before the cause scope existed names no cause, so it stays as
        // captured, as every causeless leg does (no positive evidence, nothing taken back):
        // an existing save walks exactly as it did.
        [Fact]
        public void FacilityUpgradeBoughtEarly_ALegRecordedWithNoCause_StaysAsCaptured()
        {
            GameAction committed, oldLeg, newLeg;
            var ledger = EarlyUpgradeWithLegs(null, out committed, out oldLeg, out newLeg);

            WalkTo(ledger);
            Assert.Equal(GameActionNotCountedReason.PurchaseAlreadyOwned, committed.NotCountedReason);
            Assert.False(ConversionLegBinding.IsCausedLeg(oldLeg));
            Assert.True(oldLeg.Effective);
            Assert.Equal(GameActionNotCountedReason.None, oldLeg.NotCountedReason);
            Assert.True(newLeg.Effective);
        }

        private static List<GameAction> EarlyUpgradeWithLegs(string cause,
            out GameAction committed, out GameAction oldLeg, out GameAction newLeg)
        {
            var ledger = Seeds(500000f, 0f, 50f);
            committed = new GameAction
            {
                UT = 4 * Year, CaptureSequence = 11, Type = GameActionType.FacilityUpgrade,
                FacilityId = Vab, ToLevel = 2, FacilityCost = 150000f
            };
            ledger.Add(committed);
            oldLeg = LedgerOrchestrator.BuildStrategyConversionAction(4 * Year,
                new StrategyConversionLeg { Currency = StrategyConversionCurrency.Reputation, Delta = -6.0 },
                "StructureConstruction");
            oldLeg.CaptureSequence = 12;
            oldLeg.ConversionCause = cause;
            ledger.Add(oldLeg);
            ledger.Add(new GameAction
            {
                UT = 1 * Year, CaptureSequence = 20, Type = GameActionType.FacilityUpgrade,
                FacilityId = Vab, ToLevel = 2, FacilityCost = 150000f
            });
            newLeg = LedgerOrchestrator.BuildStrategyConversionAction(1 * Year,
                new StrategyConversionLeg { Currency = StrategyConversionCurrency.Reputation, Delta = -6.0 },
                "StructureConstruction");
            newLeg.CaptureSequence = 21;
            newLeg.ConversionCause = cause;
            ledger.Add(newLeg);
            return ledger;
        }
    }
}
