using System;
using System.Collections.Generic;
using System.Linq;
using Parsek.Patches;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// A supported mod's money (<see cref="ModMoneyScope"/>, todo RESEARCHBODIES-SUPPORT): filed
    /// under the mod and the planet it was for, income and costs each counted once after a
    /// rewind, a refund ending what its reason cost.
    /// </summary>
    [Collection("Sequential")]
    public class ModMoneyTests : IDisposable
    {
        private const string Duna = "ResearchBodies: Duna";

        private readonly List<string> logLines = new List<string>();
        private readonly RecalculationModuleSet modules = new RecalculationModuleSet();
        private readonly FundsModule funds = new FundsModule();
        private readonly ScienceModule science = new ScienceModule();

        public ModMoneyTests()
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
            StockShadowTakeBack.ResetForTesting();
            CrewRecoveryScope.ResetForTesting();
            ModMoneyScope.ResetForTesting();
            modules.Register(science, RecalculationModuleSet.ModuleTier.FirstTier);
            modules.Register(funds, RecalculationModuleSet.ModuleTier.SecondTier);
        }

        public void Dispose()
        {
            CrewRecoveryScope.ResetForTesting();
            ModMoneyScope.ResetForTesting();
            LedgerOrchestrator.ResetForTesting();
            Ledger.ResetForTesting();
            RecordingStore.ResetForTesting();
            MilestoneStore.ResetForTesting();
            KspStatePatcher.ResetForTesting();
            KspStatePatcher.AllowNegativeCurrencyProviderForTesting = null;
            GameStateStore.ResetForTesting();
            StockPoolReference.ResetForTesting();
            StockShadowTakeBack.ResetForTesting();
            RecordingStore.SuppressLogging = false;
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        private static GameAction Row(StockPool pool, double ut, long cseq, double delta, string reason = Duna)
        {
            GameAction row = LiveOnlyIncome.BuildChangeRow(pool, delta, ut, reason);
            row.CaptureSequence = cseq;
            return row;
        }

        private static List<TimelineBreak> Breaks(params (long hw, double ut)[] list)
            => list.Select(b => new TimelineBreak { CaptureHighWater = b.hw, UT = b.ut, Kind = "PlainRewind" }).ToList();

        private static List<LiveOnlyAbsorbDecision> Decide(List<TimelineBreak> breaks, params GameAction[] rows)
            => LiveOnlyIncome.DecideAbsorb(RecalculationEngine.SortActions(rows.ToList()), breaks, 1);

        // ------------------------------------------------------------------
        // The scope
        // ------------------------------------------------------------------

        // catches: an inner call closing the outer scope, or a throwing mod method leaving one open.
        [Fact]
        public void Scope_Nests_AndClosesToTheDepthItOpenedAt()
        {
            Assert.Null(ModMoneyScope.CurrentReason);
            int outer = ModMoneyScope.Open("A");
            int inner = ModMoneyScope.Open("B");
            Assert.Equal("B", ModMoneyScope.CurrentReason);
            ModMoneyScope.CloseTo(inner);
            Assert.Equal("A", ModMoneyScope.CurrentReason);
            ModMoneyScope.Open("C");
            ModMoneyScope.CloseTo(outer);
            Assert.Null(ModMoneyScope.CurrentReason);
        }

        // catches: an overrun writing past the array, or its close shutting an outer scope.
        [Fact]
        public void Scope_TooDeep_OpensNothing_AndWarns()
        {
            for (int i = 0; i < 8; i++)
                ModMoneyScope.Open("r" + i);
            int before = ModMoneyScope.Open("too deep");
            Assert.Equal("r7", ModMoneyScope.CurrentReason);
            ModMoneyScope.CloseTo(before);
            Assert.Equal("r7", ModMoneyScope.CurrentReason);
            Assert.Contains(logLines, l => l.Contains("[ModMoney]") && l.Contains("not opened"));
        }

        [Fact]
        public void RefundReason_NamesTheCostItRefunds()
        {
            string refund = ModMoneyScope.BuildReason("ResearchBodies", "Duna", true);
            string cost;
            Assert.True(ModMoneyScope.IsRefundReason(refund, out cost));
            Assert.Equal(Duna, cost);
            Assert.False(ModMoneyScope.IsRefundReason(Duna, out cost));
            Assert.Null(cost);
            Assert.False(ModMoneyScope.IsRefundReason(null, out cost));
        }

        // ------------------------------------------------------------------
        // Filing
        // ------------------------------------------------------------------

        // catches: a cost dropped (the unconverted-reason door files gains only) or a gain filed
        // under stock's None instead of the planet.
        [Fact]
        public void CaptureModQuery_FilesGainsAndCosts_UnderTheScopeReason()
        {
            Assert.Equal(1, LiveOnlyIncome.CaptureModQuery(
                new StrategyConversionQuery { InputFunds = -45000f }, 100.0, Duna));
            Assert.Equal(1, LiveOnlyIncome.CaptureModQuery(
                new StrategyConversionQuery { InputScience = 150f }, 101.0, Duna));
            Assert.Equal(0, LiveOnlyIncome.CaptureModQuery(new StrategyConversionQuery(), 102.0, Duna));

            GameAction cost = Ledger.Actions.Single(a => a.Type == GameActionType.FundsSpending);
            Assert.Equal(45000f, cost.FundsSpent);
            Assert.Equal(Duna, cost.IncomeReason);
            Assert.Equal(FundsSpendingSource.LiveOnly, cost.FundsSpendingSource);
            Assert.Null(cost.RecordingId);
            GameAction gain = Ledger.Actions.Single(a => a.Type == GameActionType.ScienceLabEarning);
            Assert.Equal(150f, gain.ScienceAwarded);
            Assert.Equal(Duna, gain.IncomeReason);
            Assert.Contains(logLines, l => l.Contains("[LiveOnlyIncome]") && l.Contains("loss filed") && l.Contains(Duna));
        }

        // catches: a mod's cost forgiven at 0 like a cheat, or not held back ahead of its date.
        [Fact]
        public void ModCost_IsACostRow_ACheatLossIsNot()
        {
            GameAction cost = Row(StockPool.Funds, 100, 5, -45000);
            GameAction cheat = LiveOnlyIncome.BuildCheatChangeRow(StockPool.Funds, -45000, 100);
            Assert.True(LiveOnlyIncome.IsModCostRow(cost));
            Assert.True(FundsModule.IsFundsCostRow(cost));
            Assert.False(FundsModule.IsLiveOnlyFundsLoss(cost));
            Assert.False(LiveOnlyIncome.IsModCostRow(cheat));
            Assert.False(FundsModule.IsFundsCostRow(cheat));

            GameAction science = Row(StockPool.Science, 100, 5, -10);
            Assert.True(ScienceModule.IsScienceCostRow(science));
            Assert.False(ScienceModule.IsLiveOnlyScienceLoss(science));
            Assert.False(LiveOnlyIncome.IsModCostRow(Row(StockPool.Funds, 100, 5, 45000)));
        }

        // ------------------------------------------------------------------
        // Counted once
        // ------------------------------------------------------------------

        // Rewind to 50, start the same plan at 70; the kept plan is dated 100.
        [Fact]
        public void Cost_RepeatedAfterARewind_IsChargedOnce()
        {
            GameAction kept = Row(StockPool.Funds, 100, 5, -115000);
            GameAction repeat = Row(StockPool.Funds, 70, 12, -115000);
            var d = Assert.Single(Decide(Breaks((10, 50)), kept, repeat));
            Assert.Same(kept, d.Row);
            Assert.Equal(0.0, d.Credited, 3);
            Assert.Equal(115000.0, d.Absorbed, 3);
            Assert.Equal(0.0, d.TakeBack, 3); // the kept row was never charged on this timeline
        }

        // The repeat comes after the kept row's date: stock charged it, so it is given back.
        [Fact]
        public void Cost_RepeatedAfterTheKeptRowsDate_IsGivenBack()
        {
            GameAction kept = Row(StockPool.Funds, 100, 5, -45000);
            GameAction repeat = Row(StockPool.Funds, 120, 12, -45000);
            LiveOnlyIncome.ApplyAbsorb(RecalculationEngine.SortActions(new List<GameAction> { kept, repeat }),
                Breaks((10, 50)), 1);
            Assert.Equal(45000f, repeat.LiveOnlyAbsorbed);
            Assert.Equal(-45000f, repeat.TakeBackFunds);
            Assert.Contains("cost another timeline paid", repeat.TakeBackWitness);
            Assert.Equal(0f, kept.LiveOnlyAbsorbed);
        }

        [Fact]
        public void Cost_BeyondWhatTheOtherTimelinePaid_IsCharged()
        {
            GameAction kept = Row(StockPool.Funds, 100, 5, -45000);
            var d = Decide(Breaks((10, 50)), kept,
                Row(StockPool.Funds, 110, 12, -45000), Row(StockPool.Funds, 120, 13, -45000));
            // 90000 paid here against 45000 there: one of the two repeats is new.
            Assert.Equal(45000.0, d.Sum(x => x.Absorbed), 3);
        }

        // catches: income and costs of one planet netted against each other.
        [Fact]
        public void GainsAndCosts_OfOneReason_AreSeparateGroups()
        {
            var d = Decide(Breaks((10, 50)),
                Row(StockPool.Science, 100, 5, 150), Row(StockPool.Science, 70, 12, 150),
                Row(StockPool.Funds, 101, 6, -45000), Row(StockPool.Funds, 71, 13, -45000));
            Assert.Equal(2, d.Count);
            Assert.All(d, x => Assert.False(x.OnCurrentTimeline));
        }

        [Fact]
        public void AnotherPlanet_IsAnotherCost()
        {
            Assert.Empty(Decide(Breaks((10, 50)),
                Row(StockPool.Funds, 100, 5, -45000), Row(StockPool.Funds, 70, 12, -45000, "ResearchBodies: Ike")));
        }

        // Plan at 70, stopped at 80 (refund), kept plan at 100: refunded in full, charged again.
        [Fact]
        public void Refund_EndsTheCost_SoALaterPlanIsChargedAgain()
        {
            GameAction repeat = Row(StockPool.Funds, 70, 12, -70000);
            GameAction refund = Row(StockPool.Funds, 80, 13, 70000, Duna + ModMoneyScope.RefundSuffix);
            GameAction kept = Row(StockPool.Funds, 100, 5, -70000);
            Assert.Empty(Decide(Breaks((10, 50)), kept, repeat, refund));
        }

        // catches: the refund of a plan the mod never charged for (a fly-by's free research, or
        // bills paid before this version) taken away by any rewind, before it or after it.
        [Theory]
        [InlineData(20, 5)]   // paid long before the rewind to 50
        [InlineData(80, 13)]  // paid after it
        [InlineData(80, 5)]   // paid on the abandoned timeline, kept
        public void Refund_OfAPlanNeverCharged_IsPaidInFull(double ut, long capture)
        {
            Assert.Empty(Decide(Breaks((10, 50)), Refund(ut, capture)));
        }

        [Fact]
        public void Refund_LargerThanTheBills_IsPaidInFull()
        {
            Assert.Empty(Decide(Breaks((10, 50)), Row(StockPool.Funds, 20, 5, -45000), Refund(80, 13)));
        }

        // The plan was running at the rewind; both timelines stop it.
        [Theory]
        [InlineData(80, 100)]
        [InlineData(100, 80)]
        public void Refund_BothTimelinesGot_IsPaidOnce(double newUT, double keptUT)
        {
            GameAction repeat = Refund(newUT, 13);
            GameAction kept = Refund(keptUT, 6);
            var d = Assert.Single(Decide(Breaks((10, 50)), Row(StockPool.Funds, 20, 5, -70000), repeat, kept));
            Assert.Same(newUT > keptUT ? repeat : kept, d.Row);
            Assert.Equal(0.0, d.Credited, 3);
            Assert.Equal(newUT > keptUT ? 70000.0 : 0.0, d.TakeBack, 3);
        }

        // catches: a monthly bill of the running plan taken for a new plan, whose stop is then
        // paid again although the kept stop already paid it.
        [Fact]
        public void Refund_OfAPlanThatRanPastTheKeptStop_IsPaidOnce()
        {
            GameAction stop = Refund(300, 15);
            List<LiveOnlyAbsorbDecision> all = Decide(Breaks((10, 50)),
                Row(StockPool.Funds, 100, 5, -70000), Refund(200, 6),
                Row(StockPool.Funds, 150, 13, -70000), Row(StockPool.Funds, 210, 14, -45000), stop);
            Assert.Equal(new[] { 13L, 15L }, all.Select(d => d.Row.CaptureSequence));
            Assert.All(all, d => Assert.Equal(0.0, d.Credited, 3));
        }

        [Fact]
        public void Refund_OfANewPlanAfterTheKeptStop_IsPaidToo()
        {
            Assert.Empty(Decide(Breaks((10, 50)),
                Row(StockPool.Funds, 100, 5, -70000), Refund(200, 6),
                Row(StockPool.Funds, 300, 13, -70000), Refund(400, 14)));
        }

        private static GameAction Refund(double ut, long capture)
        {
            return Row(StockPool.Funds, ut, capture, 70000, Duna + ModMoneyScope.RefundSuffix);
        }

        [Fact]
        public void Refund_WithoutARewind_IsPaidInFull()
        {
            Assert.Empty(Decide(Breaks(),
                Row(StockPool.Funds, 70, 1, -70000),
                Row(StockPool.Funds, 80, 2, 70000, Duna + ModMoneyScope.RefundSuffix)));
        }

        // The two pool modules read the charged part.
        [Fact]
        public void Walk_ChargesTheRepeatedCostOnce()
        {
            StockShadowTakeBack.ResetForTesting();
            GameAction kept = Row(StockPool.Funds, 100, 5, -45000);
            GameAction repeat = Row(StockPool.Funds, 70, 12, -45000);
            GameAction sciKept = Row(StockPool.Science, 100, 6, -10);
            kept.LiveOnlyAbsorbed = 45000f;
            sciKept.LiveOnlyAbsorbed = 4f;
            double delta;
            Assert.True(FundsModule.TryGetRowDelta(kept, out delta));
            Assert.Equal(0.0, delta, 3);
            Assert.True(FundsModule.TryGetRowDelta(repeat, out delta));
            Assert.Equal(-45000.0, delta, 3);
            Assert.True(ScienceModule.TryGetRowDelta(sciKept, out delta));
            Assert.Equal(-6.0, delta, 3);

            var actions = new List<GameAction>
            {
                new GameAction { UT = 0, Type = GameActionType.FundsInitial, InitialFunds = 100000f },
                new GameAction { UT = 0, Type = GameActionType.ScienceInitial, InitialScience = 50f },
                Row(StockPool.Funds, 70, 12, -45000),
                Row(StockPool.Science, 71, 13, -10),
                Row(StockPool.Science, 72, 14, 150),
            };
            RecalculationEngine.Recalculate(modules, actions, null);
            Assert.Equal(55000.0, funds.GetRunningBalance(), 3);
            Assert.Equal(190.0, science.GetRunningScience(), 3);
        }

        [Fact]
        public void Timeline_NamesThePlanet()
        {
            Assert.Equal("Loss (ResearchBodies: Duna) -45000",
                GameActionDisplay.FormatLiveOnlyIncome(Row(StockPool.Funds, 100, 5, -45000)));
            Assert.Equal("Income (ResearchBodies: Duna) +150 sci",
                GameActionDisplay.FormatLiveOnlyIncome(Row(StockPool.Science, 100, 5, 150)));
        }

        // catches: a ship's id shown to the player, or two ships' bonuses sharing one reason.
        [Fact]
        public void Subject_KeepsPaymentsApart_AndIsNotShown()
        {
            string reason = ModMoneyScope.BuildReason("Strategia", "Massive Launches", false);
            string a = ModMoneyScope.WithSubject(reason, "ship 1");
            Assert.NotEqual(a, ModMoneyScope.WithSubject(reason, "ship 2"));
            Assert.Equal(reason, ModMoneyScope.WithSubject(reason, null));
            Assert.Equal(reason, ModMoneyScope.DisplayReason(a));
            Assert.Equal(Duna, ModMoneyScope.DisplayReason(Duna));
            Assert.Null(ModMoneyScope.DisplayReason(null));
            Assert.Equal("Income (Strategia: Massive Launches) +40000",
                GameActionDisplay.FormatLiveOnlyIncome(Row(StockPool.Funds, 100, 5, 40000, a)));
        }

        // ------------------------------------------------------------------
        // Reputation (Strategia's Media Circus and Free Ice Cream)
        // ------------------------------------------------------------------

        private const string IceCream = "Strategia: Free Ice Cream";

        // catches: a mod's reputation dropped, filed under stock's reason, or curved again.
        [Fact]
        public void CaptureModReputation_FilesWhatStockApplied()
        {
            Assert.True(LiveOnlyIncome.CaptureModReputation(2.4, 100.0, IceCream));
            Assert.True(LiveOnlyIncome.CaptureModReputation(-7.0, 101.0, IceCream));
            Assert.False(LiveOnlyIncome.CaptureModReputation(0.0, 102.0, IceCream));
            List<GameAction> rows = Ledger.Actions.Where(a => a.IncomeReason == IceCream).ToList();
            Assert.Equal(2, rows.Count);
            Assert.Equal(ReputationSource.LiveOnly, rows[0].RepSource);
            Assert.Equal(2.4f, rows[0].NominalRep);
            Assert.Equal(ReputationPenaltySource.LiveOnly, rows[1].RepPenaltySource);
            Assert.Equal(7f, rows[1].NominalPenalty);
            Assert.True(LiveOnlyIncome.IsModReputationLoss(rows[1]));
            Assert.False(LiveOnlyIncome.IsModCostRow(rows[1]));
        }

        // catches: a repeated tick or a repeated take-back paid twice, or a gain and a loss of
        // one strategy cancelling each other.
        [Fact]
        public void Reputation_GainAndLoss_AreEachCountedOnce()
        {
            GameAction repeatGain = Row(StockPool.Reputation, 60, 12, 2.4, IceCream);
            GameAction keptGain = Row(StockPool.Reputation, 100, 5, 2.4, IceCream);
            GameAction repeatLoss = Row(StockPool.Reputation, 70, 13, -2.4, IceCream);
            GameAction keptLoss = Row(StockPool.Reputation, 110, 6, -4.8, IceCream);
            List<LiveOnlyAbsorbDecision> d = Decide(Breaks((10, 50)), repeatGain, keptGain, repeatLoss, keptLoss);
            Assert.Equal(2, d.Count);
            Assert.Same(keptGain, d[0].Row);
            Assert.Equal(0.0, d[0].Credited, 4);
            Assert.Same(keptLoss, d[1].Row);
            Assert.Equal(2.4, d[1].Credited, 4);
        }

        private static List<CrewRecoveryScope.Member> Crew(params (string name, uint launch)[] who)
            => who.Select(w => new CrewRecoveryScope.Member { Name = w.name, Launch = w.launch }).ToList();

        /// <summary>The reasons stock's handler gives the reputation of a recovered crew.</summary>
        private static List<string> Pay(params (string name, uint launch)[] who)
        {
            var reasons = new List<string>();
            Assert.True(CrewRecoveryScope.BeginPayments(2.5f, Crew(who)));
            for (int i = 0; i < who.Length; i++)
            {
                CrewRecoveryScope.NextPayment();
                reasons.Add(ModMoneyScope.CurrentReason);
            }
            CrewRecoveryScope.EndPayments();
            Assert.Null(ModMoneyScope.CurrentReason);
            return reasons;
        }

        private static GameAction[] Rows(double ut, long cseq, List<string> reasons)
            => reasons.Select((r, i) => Row(StockPool.Reputation, ut, cseq + i, 2.5, r)).ToArray();

        private static double Absorbed(params GameAction[][] flights)
            => Decide(Breaks((10, 50)), flights.SelectMany(f => f).ToArray()).Sum(d => d.Absorbed);

        // catches: a scope opened where stock pays nothing, or one payment naming the whole crew.
        [Fact]
        public void CrewRecovered_EachPaymentNamesOneKerbal()
        {
            Assert.False(CrewRecoveryScope.BeginPayments(0f, Crew(("Jeb", 7))));
            CrewRecoveryScope.NextPayment();
            Assert.Null(ModMoneyScope.CurrentReason);
            Assert.False(CrewRecoveryScope.BeginPayments(2.5f, Crew()));
            List<string> paid = Pay(("Jeb", 7), ("Bill", 7));
            Assert.Equal(new[] { "Crew recovered [kerbal Jeb launch 7]", "Crew recovered [kerbal Bill launch 7]" }, paid);
            Assert.Equal("Income (Crew recovered) +2.5 rep",
                GameActionDisplay.FormatLiveOnlyIncome(Row(StockPool.Reputation, 60, 5, 2.5, paid[0])));
        }

        // catches: a return paid twice after a Re-Fly of the same launch, also when the crew comes
        // back in other ships than before (each split gives a ship a new id).
        [Fact]
        public void CrewRecovered_FlownAgain_CountsOnce()
        {
            GameAction[] before = Rows(100, 5, Pay(("Jeb", 7), ("Bill", 7)));
            Assert.Equal(5.0, Absorbed(before, Rows(90, 12, Pay(("Bill", 7), ("Jeb", 7)))), 4);
            Assert.Equal(5.0, Absorbed(before, Rows(110, 12, Pay(("Jeb", 7))), Rows(120, 13, Pay(("Bill", 7)))), 4);
        }

        // catches: a return nobody was paid for before taken as a repeat: a kerbal the first try
        // lost, or the same kerbal's next flight.
        [Fact]
        public void CrewRecovered_ANewReturn_IsPaid()
        {
            GameAction[] before = Rows(100, 5, Pay(("Jeb", 7)));
            Assert.Equal(0.0, Absorbed(before, Rows(90, 12, Pay(("Bill", 7)))), 4);
            Assert.Equal(0.0, Absorbed(before, Rows(200, 12, Pay(("Jeb", 8)))), 4);
        }

        // catches: a mod's payment for a kerbal named by the kerbal alone while his ship is recovered.
        [Fact]
        public void KerbalSubject_NamesTheLaunch_WhileHisShipIsRecovered()
        {
            IList<CrewRecoveryScope.Member> before = CrewRecoveryScope.Open(Crew(("Jeb", 7)));
            Assert.Equal("kerbal Jeb launch 7", CrewRecoveryScope.SubjectOf("Jeb"));
            Assert.Equal("kerbal Val", CrewRecoveryScope.SubjectOf("Val"));
            CrewRecoveryScope.Close(before);
            Assert.Equal("kerbal Jeb", CrewRecoveryScope.SubjectOf("Jeb"));
        }

        // catches: a patch bound to a method stock does not have.
        [Theory]
        [InlineData(typeof(CrewRecoveryScopePatch))]
        [InlineData(typeof(CrewRecoveryReputationPatch))]
        [InlineData(typeof(CrewRecoveryPaymentPatch))]
        public void CrewRecovered_Patches_BindStocksMethods(Type patchType)
        {
            var patch = (HarmonyLib.HarmonyPatch)Attribute.GetCustomAttribute(patchType, typeof(HarmonyLib.HarmonyPatch));
            Assert.NotNull(HarmonyLib.AccessTools.DeclaredMethod(
                patch.info.declaringType, patch.info.methodName, patch.info.argumentTypes));
        }

        // catches: the walk running a stored reputation change through stock's curve, leaving the
        // absorbed part in, or curving the take-back.
        [Fact]
        public void Reputation_Walk_LeavesOutTheAbsorbedPart_AndTakesBackWhatStockApplied()
        {
            var gain = Row(StockPool.Reputation, 60, 12, 20, IceCream);
            var loss = Row(StockPool.Reputation, 70, 13, -30, IceCream);
            var seed = new GameAction { UT = 0, Type = GameActionType.ReputationInitial, InitialReputation = 400f };
            var rep = new ReputationModule();
            gain.LiveOnlyAbsorbed = 15f;
            gain.TakeBackRep = 15f;
            loss.LiveOnlyAbsorbed = 30f;
            loss.TakeBackRep = -30f;
            rep.Reset();
            rep.ProcessAction(seed);
            rep.ProcessAction(gain);
            Assert.Equal(405.0, (double)rep.GetRunningRep(), 3);
            rep.ProcessAction(loss);
            Assert.Equal(405.0, (double)rep.GetRunningRep(), 3);
            Assert.Equal(15.0, rep.GetTakeBackDeltas()[gain.ActionId], 3);
            Assert.Equal(-30.0, rep.GetTakeBackDeltas()[loss.ActionId], 3);
        }

        // catches: the take-back of a repeated reputation loss stamped with the wrong sign.
        [Fact]
        public void ApplyAbsorb_RepeatedReputationLoss_IsGivenBack()
        {
            GameAction kept = Row(StockPool.Reputation, 60, 5, -50, IceCream);
            GameAction repeat = Row(StockPool.Reputation, 70, 12, -50, IceCream);
            LiveOnlyIncome.ApplyAbsorb(
                RecalculationEngine.SortActions(new List<GameAction> { kept, repeat }), Breaks((10, 50)), 1);
            Assert.Equal(50f, repeat.LiveOnlyAbsorbed);
            Assert.Equal(-50f, repeat.TakeBackRep);
        }
    }
}
