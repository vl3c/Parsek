using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Parsek.Patches;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The mods that pay on their own calendar (todo CALENDAR-MODS-MONEY): State Funding, Bureaucracy
    /// and Mission Controller 3. A period paid again after a rewind counts once, another period is
    /// another payment, and the same holds for their costs and the reputation they take. The stand-ins
    /// carry the names of State Funding Continued 0.6.19.1, Bureaucracy 1.8.14 and Mission Controller
    /// 3.4.1.
    /// </summary>
    [Collection("Sequential")]
    public class PayingModTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();

        public PayingModTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.ResetRateLimitsForTesting();
            GameStateStore.SuppressLogging = true;
            RecordingStore.SuppressLogging = true;
            KspStatePatcher.SuppressUnityCallsForTesting = true;
            KspStatePatcher.AllowNegativeCurrencyProviderForTesting = () => false;
            GameStateStore.ResetForTesting();
            MilestoneStore.ResetForTesting();
            RecordingStore.ResetForTesting();
            LedgerOrchestrator.ResetForTesting();
            Ledger.ResetForTesting();
            StockPoolReference.ResetForTesting();
            ModMoneyScope.ResetForTesting();
            StockShadowTakeBack.ResetForTesting();
        }

        public void Dispose()
        {
            ModMoneyScope.ResetForTesting();
            StockShadowTakeBack.ResetForTesting();
            KspStatePatcher.ResetForTesting();
            KspStatePatcher.AllowNegativeCurrencyProviderForTesting = null;
            GameStateStore.ResetForTesting();
            MilestoneStore.ResetForTesting();
            RecordingStore.ResetForTesting();
            LedgerOrchestrator.ResetForTesting();
            Ledger.ResetForTesting();
            StockPoolReference.ResetForTesting();
            RecordingStore.SuppressLogging = false;
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

#pragma warning disable IDE0051, IDE0060, 0649, 0414
        private class ReviewManager { public void CompleteReview() { } }
        private class Review { public int year = 3; }
        private class OddReview { public string year = "3"; }

        private class BudgetEvent
        {
            public double CompletionTime = 648000.2;
            public void OnEventCompleted() { }
        }

        private class CurrencyEvent
        {
            public string Name = "HappyAccident";
            protected void OnEventAccepted() { }
        }

        private class Crew
        {
            public string Name { get; private set; } = "Jebediah Kerman";
            public double retirementDate;
        }

        private class Utilities
        {
            public static Utilities Instance;
            public bool IsBootstrapBudgetCycle;
        }

        // Mission Controller 3.4.1: no NotifyApiStageRecovered, which only its later source has.
        private static class StageEngine
        {
            private static bool EvaluateAndApplyRecovery(Vessel vessel, object settings) => false;
            private static void HandleCrewedVesselDestroy(Vessel vessel, int crew, object settings) { }
            internal static void TryProcessOrbitalStageUnload(Vessel vessel) { }
            internal static void ProcessSuborbitalStagesOnSceneExit() { }
        }
#pragma warning restore IDE0051, IDE0060, 0649, 0414

        private static PayingMethod Method(string type, string method) => PayingMods.Find(type, method);

        // ------------------------------------------------------------------
        // Finding the methods
        // ------------------------------------------------------------------

        // catches: a mod that is not installed reported as broken, or a renamed method in silence.
        [Fact]
        public void Methods_OfTheLoadedModAreFound_AndRenamedOnesNamed()
        {
            var missing = new List<string>();
            Func<string, Type> types = n => n == "StateFunding.ReviewManager" ? typeof(ReviewManager)
                : n == PayingMods.BudgetEventType ? typeof(BudgetEvent)
                : n == "Bureaucracy.CurrencyEvent" ? typeof(CurrencyEvent) : null;

            Assert.Equal("CompleteReview", Assert.Single(PayingMods.FindMethods(
                a => a == PayingMods.StateFundingAssemblies, types, missing)).Name);
            Assert.Empty(missing);

            List<MethodBase> found = PayingMods.FindMethods(a => a == PayingMods.BureaucracyAssemblies, types, missing);
            Assert.Equal(new[] { "OnEventCompleted", "OnEventAccepted" }, found.Select(m => m.Name));
            Assert.Contains("Bureaucracy.UiController.TrainKerbal", missing);
            Assert.DoesNotContain(missing, m => m.StartsWith("MissionControllerEC"));
        }

        [Fact]
        public void MissionController341_HasEveryStageMethod()
        {
            string[] names = MissionControllerStagePatch.StageMethods
                .Concat(new[] { MissionControllerStagePatch.SceneExitMethod }).ToArray();
            Assert.Equal(4, PayingMods.Resolve("x", names, "y", n => typeof(StageEngine)).Count);
            Assert.DoesNotContain(logLines, l => l.Contains("was not found"));
            Assert.Empty(PayingMods.Resolve("x", new[] { "Gone" }, "stages may count twice", n => typeof(StageEngine)));
            Assert.Contains(logLines, l => l.Contains("[PayingMods]") && l.Contains("x.Gone was not found - stages may count twice"));
        }

        [Fact]
        public void ModAbsent_HooksAreSkipped_WithOneLine()
        {
            Assert.False(PayingMods.Prepare("a", "Bureaucracy", PayingMods.BureaucracyAssemblies));
            Assert.False(PayingMods.Prepare("b", "Bureaucracy", PayingMods.BureaucracyAssemblies));
            Assert.Single(logLines, l => l.Contains("[PayingMods]") && l.Contains("Bureaucracy not loaded"));
        }

        // ------------------------------------------------------------------
        // The reason
        // ------------------------------------------------------------------

        // catches: two periods, kerbals or contracts sharing one reason, or the player shown a number.
        [Fact]
        public void Reason_NamesThePeriodAndHidesIt()
        {
            PayingMethod budget = Method(PayingMods.BudgetEventType, PayingMods.BudgetMethod);
            string january = PayingMods.ReasonFor(budget, new BudgetEvent(), new object[0]);
            Assert.Equal("Bureaucracy: budget [due 648000]", january);
            Assert.Equal(january, PayingMods.ReasonFor(budget, new BudgetEvent { CompletionTime = 648000.4 }, null));
            Assert.NotEqual(january, PayingMods.ReasonFor(budget, new BudgetEvent { CompletionTime = 1296000 }, null));
            Assert.Equal("Bureaucracy: budget", ModMoneyScope.DisplayReason(january));

            Assert.Equal("Bureaucracy: event [HappyAccident]", PayingMods.ReasonFor(
                Method("Bureaucracy.CurrencyEvent", "OnEventAccepted"), new CurrencyEvent(), null));
            Assert.Equal("Bureaucracy: crew training [Jebediah Kerman]", PayingMods.ReasonFor(
                Method("Bureaucracy.UiController", "TrainKerbal"), new object(), new object[] { new Crew() }));
            Assert.Equal("Mission Controller: revert fee", PayingMods.ReasonFor(
                Method("MissionControllerEC.RevertWindow", "ApplyPendingChargeIfNeeded"), null, new object[0]));
            Assert.Null(PayingMods.ReasonFor(null, null, null));
        }

        // The research the mod holds back and gives out later are one subject's two sides.
        [Fact]
        public void Research_HeldBackAndFinished_NameTheSameScience()
        {
            var subject = new ScienceSubject("mysteryGoo@KerbinSrfLandedLaunchPad", "Goo", 1f, 1f, 10f);
            string held = PayingMods.ReasonFor(Method("Bureaucracy.ExternalListeners", "OnScienceReceived"),
                null, new object[] { 5f, subject, null, false });
            Assert.Equal("Bureaucracy: research [mysteryGoo@KerbinSrfLandedLaunchPad]", held);
        }

        // catches: the period's scope left open after the review, or opened by a look at a review.
        [Fact]
        public void Review_IsNamedAfterItsPeriod_AndClosedWithIt()
        {
            StateFundingReviewPeriodPatch.NamePeriod(new Review());
            Assert.Null(ModMoneyScope.CurrentReason);

            int state = PayingMods.Open(Method("StateFunding.ReviewManager", "CompleteReview"), new ReviewManager(), null);
            StateFundingReviewPeriodPatch.NamePeriod(new Review());
            Assert.Equal("State Funding: review [period 3]", ModMoneyScope.CurrentReason);
            PayingMods.Close(state);
            Assert.Null(ModMoneyScope.CurrentReason);

            state = PayingMods.Open(Method("StateFunding.ReviewManager", "CompleteReview"), new ReviewManager(), null);
            StateFundingReviewPeriodPatch.NamePeriod(new OddReview());
            Assert.Equal("State Funding: review", ModMoneyScope.CurrentReason);
            PayingMods.Close(state);
            Assert.Contains(logLines, l => l.Contains("no period number"));
        }

        // ------------------------------------------------------------------
        // Counted once per period
        // ------------------------------------------------------------------

        private static GameAction Pay(int period, double ut, long capture, double amount, StockPool pool = StockPool.Funds)
        {
            GameAction row = LiveOnlyIncome.BuildChangeRow(pool, amount, ut, PayingMods.ReviewReason(period));
            row.CaptureSequence = capture;
            return row;
        }

        /// <summary>What the timeline holds of the rows at its end, after a rewind to 150 that
        /// left the capture order at 10, and what the last update takes back.</summary>
        private static (double credited, double takenBack) Settle(params GameAction[] rows)
        {
            var breaks = new List<TimelineBreak> { new TimelineBreak { CaptureHighWater = 10, UT = 150, Kind = "PlainRewind" } };
            LiveOnlyIncome.ApplyAbsorb(RecalculationEngine.SortActions(rows.ToList()), breaks, 1);
            return (rows.Sum(r => (LiveOnlyIncome.IsLoss(r) ? -1 : 1) * (LiveOnlyIncome.CapturedAmount(r) - r.LiveOnlyAbsorbed)),
                rows.Sum(r => r.TakeBackFunds + r.TakeBackRep));
        }

        // January (100), February (200) and March (300) were paid; the rewind goes between January
        // and February. February is paid again: richer, the same, or poorer.
        [Theory]
        [InlineData(1000, 3000, 0)]
        [InlineData(1500, 3500, 0)]
        [InlineData(400, 3000, 0)]
        public void RewindBetweenPeriods_RepeatedPeriodCountsOnce(double again, double total, double takenBack)
        {
            (double credited, double back) = Settle(Pay(1, 100, 5, 1000), Pay(2, 200, 6, 1000), Pay(3, 300, 7, 1000),
                Pay(2, 199, 12, again));
            Assert.Equal(total, credited, 3);
            Assert.Equal(takenBack, back, 3);
        }

        // catches: one running total for all periods, where a rich February hides an unpaid March.
        [Fact]
        public void EveryPeriod_IsItsOwnPayment()
        {
            (double credited, _) = Settle(Pay(1, 100, 5, 1000), Pay(2, 200, 6, 1000),
                Pay(2, 199, 12, 3000), Pay(3, 299, 13, 1000));
            Assert.Equal(5000.0, credited, 3); // 1000 + the better February + March
        }

        // The review comes later than the first time: stock paid it a second time, and that goes.
        [Fact]
        public void RepeatAfterTheFirstDate_IsTakenBack()
        {
            (double credited, double back) = Settle(Pay(2, 200, 6, 1000), Pay(2, 230, 12, 1000));
            Assert.Equal(1000.0, credited, 3);
            Assert.Equal(1000.0, back, 3);
        }

        // Wages above the budget: the month is a cost, and it too counts once at its higher value.
        [Theory]
        [InlineData(-800, -800)]
        [InlineData(-1200, -1200)]
        [InlineData(-300, -800)]
        public void CostOfAPeriod_CountsOnce(double again, double total)
        {
            Assert.Equal(total, Settle(Pay(2, 200, 6, -800), Pay(2, 199, 12, again)).credited, 3);
            Assert.Equal(total, Settle(Pay(2, 200, 6, -800, StockPool.Reputation),
                Pay(2, 199, 12, again, StockPool.Reputation)).credited, 3);
        }

        // A save from before this change: its reviews are nameless pool adjustments, which no named
        // row meets. The repeat is then paid beside the old one, as it was before, never a third time.
        [Fact]
        public void OldNamelessPayment_AndNamedRepeats_AreNeverThree()
        {
            var old = new GameAction { UT = 200, Type = GameActionType.StockPoolAdjustment, CaptureSequence = 6 };
            GameAction first = Pay(2, 199, 12, 1000);
            var breaks = new List<TimelineBreak>
            {
                new TimelineBreak { CaptureHighWater = 10, UT = 150, Kind = "PlainRewind" },
                new TimelineBreak { CaptureHighWater = 20, UT = 150, Kind = "PlainRewind" },
            };
            GameAction second = Pay(2, 198, 22, 1000);
            var rows = new List<GameAction> { old, first, second };
            LiveOnlyIncome.ApplyAbsorb(RecalculationEngine.SortActions(rows), breaks, 1);
            Assert.Equal(1000.0, 2000.0 - first.LiveOnlyAbsorbed - second.LiveOnlyAbsorbed, 3);
            Assert.False(LiveOnlyIncome.IsAbsorbRow(old));
        }

        // February's money was spent at 210. After a rewind to 150 the part the timeline needs is
        // not offered to the player, before and after February is paid again.
        [Fact]
        public void MoneySpentBeforeTheRewind_StaysReserved()
        {
            var spent = new GameAction
            {
                UT = 210, Type = GameActionType.FundsSpending, FundsSpent = 1800f,
                FundsSpendingSource = FundsSpendingSource.VesselBuild, CaptureSequence = 7,
            };
            Assert.Equal(200.0, Available(150, Pay(2, 200, 6, 1000), spent), 3);
            Assert.Equal(200.0, Available(199, Pay(2, 200, 6, 1000), spent, Pay(2, 199, 12, 1000)), 3);
            // A cost later on is kept back as well.
            Assert.Equal(50.0, Available(150, Pay(2, 200, 6, 1000), spent, Pay(3, 300, 8, -150)), 3);
        }

        /// <summary>What the player may spend at <paramref name="now"/>, right after the rewind to 150.</summary>
        private static double Available(double now, params GameAction[] rows)
        {
            Ledger.ResetForTesting();
            LedgerOrchestrator.ResetForTesting();
            StockShadowTakeBack.ResetForTesting();
            StockShadowTakeBack.AddBreakForTesting(10, 150, "PlainRewind");
            Ledger.AddAction(new GameAction { UT = 0, Type = GameActionType.FundsInitial, InitialFunds = 1000f });
            foreach (GameAction row in rows)
                Ledger.AddAction(row);
            LedgerOrchestrator.RecalculateAndPatch(now, suppressSuspiciousDrawdownWarnings: true);
            return LedgerOrchestrator.Funds.GetAvailableFunds();
        }

        // ------------------------------------------------------------------
        // What is filed
        // ------------------------------------------------------------------

        // catches: a debt beyond the player's money left on the timeline as if it had been paid.
        [Theory]
        [InlineData(-5000, -3000, false, -2000)]
        [InlineData(-5000, 100, false, -5000)]
        [InlineData(-5000, -3000, true, -5000)]
        [InlineData(-5000, -9000, false, 0)]
        [InlineData(5000, -3000, false, 5000)]
        [InlineData(-5000, double.NaN, false, -5000)]
        public void CostBeyondThePlayersMoney_IsFiledAsPaid(double charged, double left, bool allowNegative, double filed)
        {
            Assert.Equal(filed, LiveOnlyIncome.CapFundsCost(
                new StrategyConversionQuery { InputFunds = charged }, left, allowNegative).InputFunds, 3);
        }

        // catches: a strategy's cut of a budget missing from the timeline (Bureaucracy pays under the
        // contract reasons), or the science it made paid again with every repeat of the period.
        [Fact]
        public void AStrategysShare_IsInThePaymentsOwnRows()
        {
            StrategyConversionQuery net = LiveOnlyIncome.NetOfStrategies(new StrategyConversionQuery
                { InputFunds = 20000, DeltaFunds = -2000, DeltaScience = 5, DeltaReputation = 1, Reason = "Contracts" });
            Assert.Equal(1.0, net.DeltaReputation);
            Assert.Equal(2, LiveOnlyIncome.CaptureModQuery(net, 540, "Bureaucracy: budget [due 540]"));
            Assert.Equal(18000f, Ledger.Actions.Single(a => a.Type == GameActionType.FundsEarning).FundsAwarded);
            GameAction science = Ledger.Actions.Single(a => a.Type == GameActionType.ScienceLabEarning);
            Assert.Equal(5f, science.ScienceAwarded);
            Assert.Equal("Bureaucracy: budget [due 540]", science.IncomeReason);
        }

        // catches: the recorder writing a conversion leg beside a mod's rows (runs only inside KSP).
        [Fact]
        public void Wiring_AModsQuery_WritesNoConversionLeg()
        {
            string code = System.Text.RegularExpressions.Regex.Replace(
                SourceScanText.ReadCode(System.IO.Path.GetFullPath(System.IO.Path.Combine(
                    AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", "Parsek", "GameActions", "GameStateRecorder.cs"))), @"\s+", " ");
            int mod = code.IndexOf("LiveOnlyIncome.NetOfStrategies(snapshot)", StringComparison.Ordinal);
            Assert.True(mod > 0);
            int end = code.IndexOf("return; }", mod, StringComparison.Ordinal);
            int legs = code.IndexOf("CaptureConversionLegs(snapshot, ut);", mod, StringComparison.Ordinal);
            Assert.True(end > 0 && end < legs);
        }

        // catches: a recovered stage's payment taken off stock's recovery channel, or its cleanup
        // fee left without a name.
        [Fact]
        public void CostsAloneScope_LeavesAPaymentToStock()
        {
            int before = ModMoneyScope.Open(MissionControllerStagePatch.CleanupReason(17u), costsAlone: true);
            Assert.Null(ModMoneyScope.ReasonFor(TransactionReasons.VesselRecovery, 900));
            Assert.Null(ModMoneyScope.ReasonFor(TransactionReasons.VesselRecovery, 0));
            Assert.Equal("Mission Controller: lost stage cleanup #part17",
                ModMoneyScope.ReasonFor(TransactionReasons.VesselRecovery, -900));
            ModMoneyScope.CloseTo(before);
            ModMoneyScope.Open("next");
            Assert.Equal("next", ModMoneyScope.ReasonFor(TransactionReasons.VesselRecovery, 900));
        }

        [Fact]
        public void Stage_IsRecovered_OnlyWhenItPaidAndIsRecorded()
        {
            Assert.True(MissionControllerStagePatch.WasPaid(100, 900, false));
            Assert.False(MissionControllerStagePatch.WasPaid(100, 100, false));
            Assert.False(MissionControllerStagePatch.WasPaid(900, 100, false));
            Assert.False(MissionControllerStagePatch.WasPaid(100, 900, true)); // leaving the flight
            Assert.False(MissionControllerStagePatch.WasPaid(double.NaN, double.NaN, false));
            ParsekScenario.OnStageRecoveredByMod(null, "Mission Controller");
            Assert.Contains(logLines, l => l.Contains("[Scenario]") && l.Contains("not recorded as recovered"));
        }

        [Fact]
        public void FirstBudgetOfACareer_IsRecognised()
        {
            Assert.False(BureaucracyProbePatch.IsFirstBudget(null));
            Assert.False(BureaucracyProbePatch.IsFirstBudget(typeof(Utilities)));
            Utilities.Instance = new Utilities();
            Assert.False(BureaucracyProbePatch.IsFirstBudget(typeof(Utilities)));
            Utilities.Instance.IsBootstrapBudgetCycle = true;
            Assert.True(BureaucracyProbePatch.IsFirstBudget(typeof(Utilities)));
            Utilities.Instance = null;
        }

        // ------------------------------------------------------------------
        // Kerbals and replays
        // ------------------------------------------------------------------

        // catches: a kerbal a later flight needs retired (marked dead), or their date lost.
        [Fact]
        public void Retirement_WaitsForAKerbalTheTimelineHolds()
        {
            var held = new Crew { retirementDate = 100 };
            var free = new Crew { retirementDate = 100 };
            var young = new Crew { retirementDate = 900 };
            IDictionary crew = new Dictionary<string, Crew> { { "held", held }, { "free", free }, { "young", young } };
            var deferred = BureaucracyRetirementPatch.Defer(crew, name => name != "free", 500);
            Assert.Single(deferred);
            Assert.True(held.retirementDate > 500);
            Assert.Equal(100, free.retirementDate);
            Assert.Equal(900, young.retirementDate);
            BureaucracyRetirementPatch.Restore(deferred);
            Assert.Equal(100, held.retirementDate);
            Assert.Contains(logLines, l => l.Contains("retirement of 'held'") && l.Contains("waits"));
            Assert.Empty(BureaucracyRetirementPatch.Defer(null, name => true, 500));
        }

        [Fact]
        public void ReplayedVessels_AreLeftOut()
        {
            Assert.Equal(new[] { 1, 3 }, PayingMods.WithoutReplays(new[] { 1, 2, 3 }, v => v == 2));
            Assert.Null(PayingMods.DropReplays(null, "State Funding"));
        }
    }
}
