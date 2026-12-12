using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Owner ruling 2026-12-11 21:22Z, "keep it, count it once" (todo MOD-INCOME-KEEP-COUNT-ONCE):
    /// mission and mod income (a live-only row under a non-cheat unconverted reason) is kept on
    /// Parsek's own time travel like a kept cheat, dropped on a stock revert or a backwards load
    /// only when it was made after the loaded state was saved, and counted once against a repeat
    /// of the same reason and currency: the walk credits the larger of what each timeline earned,
    /// never the sum and never a debt (<see cref="LiveOnlyIncome.DecideAbsorb"/>).
    /// </summary>
    [Collection("Sequential")]
    public class ModIncomeKeepCountOnceTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();
        private readonly RecalculationModuleSet modules = new RecalculationModuleSet();
        private readonly FundsModule funds = new FundsModule();
        private readonly ScienceModule science = new ScienceModule();
        private readonly ReputationModule rep = new ReputationModule();

        public ModIncomeKeepCountOnceTests()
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
            modules.Register(science, RecalculationModuleSet.ModuleTier.FirstTier);
            modules.Register(funds, RecalculationModuleSet.ModuleTier.SecondTier);
            modules.Register(rep, RecalculationModuleSet.ModuleTier.SecondTier);
        }

        public void Dispose()
        {
            ParsekScenario.SetFlightEntryLedgerActionIdsForTesting(null);
            ParsekScenario.SetPrelaunchEntryLedgerActionIdsForTesting(null);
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

        // ------------------------------------------------------------------
        // Rows
        // ------------------------------------------------------------------

        // A null id keeps the fresh id every GameAction is born with.
        private static GameAction WithId(GameAction a, string id)
        {
            if (id != null)
                a.ActionId = id;
            return a;
        }

        private static GameAction Funds(string id, double ut, long cseq, float amount, string reason = "Mission")
            => WithId(new GameAction
            {
                UT = ut, CaptureSequence = cseq, Type = GameActionType.FundsEarning,
                FundsAwarded = amount, FundsSource = FundsEarningSource.Other, IncomeReason = reason,
            }, id);

        private static GameAction Science(string id, double ut, long cseq, float amount, string reason = "Mission")
            => WithId(new GameAction
            {
                UT = ut, CaptureSequence = cseq, Type = GameActionType.ScienceLabEarning,
                ScienceAwarded = amount, IncomeReason = reason,
            }, id);

        private static GameAction Rep(string id, double ut, long cseq, float nominal, string reason = "Mission")
            => WithId(new GameAction
            {
                UT = ut, CaptureSequence = cseq, Type = GameActionType.ReputationEarning,
                NominalRep = nominal, RepSource = ReputationSource.Other, IncomeReason = reason,
            }, id);

        private static List<TimelineBreak> Breaks(params (long hw, double ut)[] list)
            => list.Select(b => new TimelineBreak { CaptureHighWater = b.hw, UT = b.ut, Kind = "PlainRewind" }).ToList();

        private static List<LiveOnlyAbsorbDecision> Decide(List<TimelineBreak> breaks, params GameAction[] rows)
            => LiveOnlyIncome.DecideAbsorb(RecalculationEngine.SortActions(rows.ToList()), breaks, 1);

        private static LiveOnlyAbsorbDecision Of(List<LiveOnlyAbsorbDecision> ds, GameAction row)
            => ds.Single(d => d.Row == row);

        private static List<GameAction> Seeds() => new List<GameAction>
        {
            new GameAction { UT = 0, Type = GameActionType.FundsInitial, InitialFunds = 1000f },
            new GameAction { UT = 0, Type = GameActionType.ScienceInitial, InitialScience = 0f },
            new GameAction { UT = 0, Type = GameActionType.ReputationInitial, InitialReputation = 0f },
        };

        private double WalkFunds(double? cutoff, params GameAction[] rows)
        {
            var actions = Seeds();
            actions.AddRange(rows);
            RecalculationEngine.Recalculate(modules, actions, cutoff);
            return funds.GetRunningBalance() - 1000.0;
        }

        // ------------------------------------------------------------------
        // The keep rule: every load kind x a mod income row
        // ------------------------------------------------------------------

        // catches: mission or mod income dropped on Parsek's own time travel (the 2026-10-26
        // drop the ruling replaces), kept on a revert or a backwards load it was made after,
        // dropped on one that held it, or judged by UT when a held set is known.
        [Theory]
        [InlineData("Cold", "none", false)]
        [InlineData("InSessionOther", "none", false)]
        [InlineData("PlainRewind", "none", false)]
        [InlineData("ReFlyStart", "none", false)]
        [InlineData("DiscardReFly", "none", false)]
        [InlineData("StockRevert", "none", true)]
        [InlineData("StockRevert", "held", false)]
        [InlineData("StockRevert", "not-held", true)]
        [InlineData("QuickloadFlight", "none", true)]
        [InlineData("QuickloadFlight", "held", false)]
        [InlineData("QuickloadFlight", "not-held", true)]
        public void EveryLoadKind_x_AModIncomeRow(string kindName, string heldName, bool drops)
        {
            var kind = (LoadKind)Enum.Parse(typeof(LoadKind), kindName);
            GameAction before = Funds(null, 90, 0, 100f, "SomeModReason");
            GameAction mission = Funds(null, 150, 0, 300f);
            GameAction mod = Rep(null, 160, 0, 4f, "SomeModReason");
            GameAction lab = Science(null, 170, 0, 6f, "SomeModReason");
            foreach (GameAction r in new[] { before, mission, mod, lab })
                Ledger.AddAction(r);
            Func<string, bool> held = heldName == "none" ? null
                : heldName == "held" ? (Func<string, bool>)(id => true) : id => false;
            logLines.Clear();

            int dropped = LiveOnlyIncome.DropAfterTimeTravelLoad(kind, 100, held);

            Assert.Equal(drops ? 3 : 0, dropped);
            Assert.Contains(before, Ledger.Actions);
            foreach (GameAction r in new[] { mission, mod, lab })
            {
                Assert.Equal(drops, LiveOnlyIncome.ShouldDropOnLoad(r, kind, 100, null, held));
                Assert.Equal(!drops, Ledger.Actions.Contains(r));
            }
            bool namesKept = StockShadowTakeBack.IsTimeTravelLoad(kind) && !drops;
            Assert.Equal(namesKept, logLines.Any(l => l.Contains("[INFO][LiveOnlyIncome]")
                && l.Contains("Time-travel load kind=" + kind + " loadedUT=100: kept 3 mission or mod income row(s)")
                && l.Contains("FundsEarning reason=Mission funds=300@150")
                && l.Contains("ReputationEarning reason=SomeModReason nominalRep=4@160")
                && l.Contains("ScienceLabEarning reason=SomeModReason science=6@170")));
        }

        [Fact]
        public void IsModIncomeRow_IsEveryLiveOnlyRowButACheat()
        {
            Assert.True(LiveOnlyIncome.IsModIncomeRow(Funds("a", 1, 1, 1f)));
            Assert.True(LiveOnlyIncome.IsModIncomeRow(Funds("a", 1, 1, 1f, "Any")));
            Assert.False(LiveOnlyIncome.IsModIncomeRow(Funds("a", 1, 1, 1f, "Cheating")));
            Assert.False(LiveOnlyIncome.IsModIncomeRow(new GameAction { Type = GameActionType.FundsEarning }));
            Assert.False(LiveOnlyIncome.IsModIncomeRow(null));
            // A cheat is judged by the cheat rule, never by this one (and the mirror).
            Assert.False(LiveOnlyIncome.IsKeptModIncome(Funds("a", 1, 1, 1f, "Cheating"), LoadKind.PlainRewind, null));
            Assert.False(LiveOnlyIncome.IsKeptCheat(Funds("a", 1, 1, 1f), LoadKind.PlainRewind, null));
            Assert.True(LiveOnlyIncome.IsKeptModIncome(Funds("a", 1, 1, 1f), LoadKind.DiscardReFly, null));
            Assert.False(LiveOnlyIncome.IsKeptModIncome(Funds("a", 1, 1, 1f), LoadKind.StockRevert, null));
            Assert.True(LiveOnlyIncome.IsKeptModIncome(Funds("a", 1, 1, 1f), LoadKind.StockRevert, id => id == "a"));
        }

        private static ConfigNode SaveNodeOfTheLedgerNow()
        {
            var scenario = new ConfigNode("SCENARIO");
            scenario.AddNode(ParsekScenario.GameStateNodeName).AddNode(Ledger.BuildSaveNode());
            return scenario;
        }

        // catches: a stock revert after a rewind deleting the mission income the rewind kept
        // (judged by UT), or keeping the income the reverted flight made.
        [Fact]
        public void RevertAfterRewind_KeepsTheKeptIncome_DropsTheRevertedFlightsIncome()
        {
            GameAction kept = Funds(null, 150, 0, 800f);
            Ledger.AddAction(kept);
            Assert.Equal(0, LiveOnlyIncome.DropAfterTimeTravelLoad(LoadKind.PlainRewind, 100));
            Assert.Contains(kept, Ledger.Actions);

            // Launch at UT 120: the revert target holds the kept row.
            ParsekScenario.SetFlightEntryLedgerActionIdsForTesting(ParsekScenario.CollectLedgerActionIds(Ledger.Actions));
            ParsekScenario.SetPrelaunchEntryLedgerActionIdsForTesting(new HashSet<string>());
            GameAction flight = Funds(null, 130, 0, 500f);
            Ledger.AddAction(flight);
            logLines.Clear();

            Func<string, bool> held = ParsekScenario.ResolveRowsHeldByLoadedState(
                LoadKind.StockRevert, RevertKind.Launch, null);
            Assert.Equal(1, LiveOnlyIncome.DropAfterTimeTravelLoad(LoadKind.StockRevert, 120, held));

            Assert.Contains(kept, Ledger.Actions);
            Assert.DoesNotContain(flight, Ledger.Actions);
            Assert.Contains(logLines, l => l.Contains("Time-travel load kind=StockRevert loadedUT=120: kept 1 mission or mod income row(s)")
                && l.Contains("id=" + kept.ActionId));
            ParsekScenario.PruneRevertedFlightLedgerRows(120, false, RevertKind.Launch);
            Assert.Contains(kept, Ledger.Actions);
        }

        // catches: a backwards load (F9) after a rewind deleting the kept income by UT, keeping
        // income made after the save, or a cold reload of that save losing the kept row or the
        // timeline break the count-once reads.
        [Fact]
        public void F9AfterRewind_KeepsTheKeptIncome_DropsIncomeMadeAfterTheSave()
        {
            GameAction kept = Funds(null, 150, 0, 800f);
            Ledger.AddAction(kept);
            StockShadowTakeBack.AddBreakForTesting(kept.CaptureSequence, 100, "PlainRewind");
            Assert.Equal(0, LiveOnlyIncome.DropAfterTimeTravelLoad(LoadKind.PlainRewind, 100));

            ConfigNode quicksaveAt110 = SaveNodeOfTheLedgerNow();
            GameAction afterSave = Funds(null, 115, 0, 500f);
            Ledger.AddAction(afterSave);

            Func<string, bool> held = ParsekScenario.ResolveRowsHeldByLoadedState(
                LoadKind.QuickloadFlight, RevertKind.None, quicksaveAt110);
            Assert.Equal(1, LiveOnlyIncome.DropAfterTimeTravelLoad(LoadKind.QuickloadFlight, 110, held));
            Assert.Contains(kept, Ledger.Actions);
            Assert.DoesNotContain(afterSave, Ledger.Actions);

            // A cold load of the same save reads its own ledger: the kept row and the break.
            Ledger.ResetForTesting();
            StockShadowTakeBack.ResetForTesting();
            Assert.True(Ledger.LoadFromNode(quicksaveAt110.GetNode(ParsekScenario.GameStateNodeName)
                .GetNode(ParsekScenario.LedgerNodeName)));
            Assert.Contains(Ledger.Actions, a => a.ActionId == kept.ActionId && a.IncomeReason == "Mission");
            Assert.Single(StockShadowTakeBack.Breaks);
        }

        // ------------------------------------------------------------------
        // Count it once: the pure decision
        // ------------------------------------------------------------------

        [Fact]
        public void NoBreak_NothingIsAbsorbed_ARepeatOnOneTimelineIsTwoPayments()
        {
            var a = Funds("a", 150, 10, 800f);
            var b = Funds("b", 300, 20, 800f);
            Assert.Empty(Decide(new List<TimelineBreak>(), a, b));
            Assert.Equal(1600.0, WalkFunds(null, a, b), 3);
        }

        // catches: the equal repeat paid twice (plain keep, never to ship), or clawed back.
        [Fact]
        public void EqualRepeat_AfterTheKeptRow_CreditsNothing_AndStocksPaymentIsTakenBack()
        {
            var kept = Funds("K", 150, 10, 800f);
            var repeat = Funds("N", 200, 20, 800f);
            var breaks = Breaks((10, 100));
            var d = Of(Decide(breaks, kept, repeat), repeat);
            Assert.Equal(0.0, d.Credited, 6);
            Assert.Equal(800.0, d.Absorbed, 6);
            Assert.Equal(800.0, d.TakeBack, 6);
            Assert.True(d.OnCurrentTimeline);
            Assert.Single(Decide(breaks, kept, repeat));
        }

        // catches: the earlier repeat not crediting first (the player holds nothing until the
        // kept row's UT), or the kept row credited again when the clock reaches it.
        [Fact]
        public void EqualRepeat_BeforeTheKeptRow_CreditsFirst_AndTheKeptRowCreditsNothing()
        {
            var kept = Funds("K", 150, 10, 800f);
            var repeat = Funds("N", 120, 20, 800f);
            var ds = Decide(Breaks((10, 100)), kept, repeat);
            var d = Of(ds, kept);
            Assert.Single(ds);
            Assert.Equal(0.0, d.Credited, 6);
            Assert.Equal(800.0, d.Absorbed, 6);
            Assert.Equal(0.0, d.TakeBack, 6);
            Assert.False(d.OnCurrentTimeline);
        }

        [Fact]
        public void SmallerRepeat_AfterTheKeptRow_CreditsNothing_TheKeptRowStands()
        {
            var kept = Funds("K", 150, 10, 800f);
            var repeat = Funds("N", 200, 20, 500f);
            StockShadowTakeBack.AddBreakForTesting(10, 100);
            StockShadowTakeBack.SetEligibleFromForTesting(1);
            Assert.Equal(800.0, WalkFunds(null, kept, repeat), 3);
            Assert.Equal(0f, kept.LiveOnlyAbsorbed);
            Assert.Equal(500f, repeat.LiveOnlyAbsorbed);
            Assert.Equal(500f, repeat.TakeBackFunds);
        }

        [Fact]
        public void SmallerRepeat_BeforeTheKeptRow_CreditsItself_TheKeptRowTheDifference()
        {
            var kept = Funds("K", 150, 10, 800f);
            var repeat = Funds("N", 120, 20, 500f);
            StockShadowTakeBack.AddBreakForTesting(10, 100);
            Assert.Equal(500.0, WalkFunds(140, kept, repeat), 3);
            Assert.Equal(800.0, WalkFunds(160, kept, repeat), 3);
            Assert.Equal(500f, kept.LiveOnlyAbsorbed);
            Assert.Equal(0f, repeat.LiveOnlyAbsorbed);
            Assert.False(repeat.HasTakeBack);
            Assert.False(kept.HasTakeBack);
        }

        [Fact]
        public void LargerRepeat_AfterTheKeptRow_CreditsOnlyTheExtra()
        {
            var kept = Funds("K", 150, 10, 800f);
            var repeat = Funds("N", 200, 20, 1000f);
            var d = Of(Decide(Breaks((10, 100)), kept, repeat), repeat);
            Assert.Equal(200.0, d.Credited, 6);
            Assert.Equal(800.0, d.Absorbed, 6);
            Assert.Equal(800.0, d.TakeBack, 6);
            StockShadowTakeBack.AddBreakForTesting(10, 100);
            Assert.Equal(1000.0, WalkFunds(null, kept, repeat), 3);
        }

        [Fact]
        public void LargerRepeat_BeforeTheKeptRow_TheKeptRowCreditsNothing()
        {
            var kept = Funds("K", 150, 10, 800f);
            var repeat = Funds("N", 120, 20, 1000f);
            var ds = Decide(Breaks((10, 100)), kept, repeat);
            Assert.Equal(800.0, Of(ds, kept).Absorbed, 6);
            Assert.DoesNotContain(ds, d => d.Row == repeat);
            StockShadowTakeBack.AddBreakForTesting(10, 100);
            Assert.Equal(1000.0, WalkFunds(null, kept, repeat), 3);
        }

        // catches: a repeat of another reason, or of the same reason in another currency,
        // absorbed against the kept row.
        [Fact]
        public void OtherReason_OrOtherCurrency_IsNotAbsorbed()
        {
            var kept = Funds("K", 150, 10, 800f);
            var otherReason = Funds("R", 200, 20, 800f, "SomeModReason");
            var otherCurrency = Science("S", 210, 21, 800f);
            var otherRep = Rep("P", 220, 22, 800f);
            Assert.Empty(Decide(Breaks((10, 100)), kept, otherReason, otherCurrency, otherRep));
        }

        [Fact]
        public void TwoKeptRows_AndOneRepeat_TheRepeatAbsorbsAgainstTheirSum()
        {
            var k1 = Funds("K1", 150, 10, 400f);
            var k2 = Funds("K2", 160, 11, 400f);
            var small = Funds("N", 200, 20, 600f);
            var ds = Decide(Breaks((11, 100)), k1, k2, small);
            Assert.Single(ds);
            Assert.Equal(600.0, Of(ds, small).Absorbed, 6);

            var big = Funds("N", 200, 20, 1000f);
            var d = Of(Decide(Breaks((11, 100)), k1, k2, big), big);
            Assert.Equal(200.0, d.Credited, 6);
            Assert.Equal(800.0, d.TakeBack, 6);

            // A repeat between the two kept rows: 400 + 400 kept against 600 new, larger 800.
            var mid = Funds("N", 155, 20, 600f);
            StockShadowTakeBack.AddBreakForTesting(11, 100);
            Assert.Equal(400.0, WalkFunds(152, k1, k2, mid), 3);
            Assert.Equal(600.0, WalkFunds(157, k1, k2, mid), 3);
            Assert.Equal(800.0, WalkFunds(null, k1, k2, mid), 3);
        }

        // catches: the clock reaching a kept row a repeat already covered crediting it again
        // (double pay at the kept row's UT), at every cutoff and on a re-walk.
        [Fact]
        public void ClockReachesAnAbsorbedKeptRow_ItIsCreditedOnce()
        {
            var kept = Funds("K", 150, 10, 800f);
            var repeat = Funds("N", 120, 20, 800f);
            StockShadowTakeBack.AddBreakForTesting(10, 100);
            Assert.Equal(0.0, WalkFunds(110, kept, repeat), 3);
            Assert.Equal(800.0, WalkFunds(140, kept, repeat), 3);
            Assert.Equal(800.0, WalkFunds(160, kept, repeat), 3);
            Assert.Equal(800.0, WalkFunds(null, kept, repeat), 3);
            Assert.Equal(800f, kept.LiveOnlyAbsorbed);
        }

        // catches: a decision that drifts on a re-walk, or on a save and reload of the ledger
        // (the breaks and capture numbers are the only inputs, both saved).
        [Fact]
        public void ReWalk_AndReload_DecideTheSame()
        {
            StockShadowTakeBack.SetEligibleFromForTesting(1);
            Ledger.AddAction(Funds("K", 150, 10, 800f));
            StockShadowTakeBack.AddBreakForTesting(10, 100);
            Ledger.AddAction(Funds("N", 200, 20, 1000f));

            double first = WalkFunds(null, Ledger.Actions.ToArray());
            double second = WalkFunds(null, Ledger.Actions.ToArray());
            GameAction n = Ledger.Actions.Single(a => a.ActionId == "N");
            float absorbed = n.LiveOnlyAbsorbed, takeBack = n.TakeBackFunds;

            ConfigNode node = Ledger.BuildSaveNode();
            Ledger.ResetForTesting();
            StockShadowTakeBack.ResetForTesting();
            Assert.True(Ledger.LoadFromNode(node));
            double reloaded = WalkFunds(null, Ledger.Actions.ToArray());
            GameAction n2 = Ledger.Actions.Single(a => a.ActionId == "N");

            Assert.Equal(1000.0, first, 3);
            Assert.Equal(first, second, 6);
            Assert.Equal(first, reloaded, 6);
            Assert.Equal(800f, absorbed);
            Assert.Equal(absorbed, n2.LiveOnlyAbsorbed);
            Assert.Equal(takeBack, n2.TakeBackFunds);
        }

        // catches: an absorb a previous walk stamped surviving the next walk once the row that
        // caused it is gone (the derived field not reset with the others).
        [Fact]
        public void ReWalk_AfterTheRepeatIsGone_TheKeptRowCreditsInFull()
        {
            var kept = Funds("K", 150, 10, 800f);
            var repeat = Funds("N", 120, 20, 500f);
            StockShadowTakeBack.AddBreakForTesting(10, 100);
            Assert.Equal(800.0, WalkFunds(null, kept, repeat), 3);
            Assert.Equal(500f, kept.LiveOnlyAbsorbed);

            Assert.Equal(800.0, WalkFunds(null, kept), 3);
            Assert.Equal(0f, kept.LiveOnlyAbsorbed);
        }

        // catches: the projection (what the player may spend now) counting an absorbed kept row
        // still ahead of the clock at its captured amount, so a committed purchase after it
        // reads as funded by money the career will not get.
        [Fact]
        public void Projection_CountsAnAbsorbedKeptRowOnlyByWhatItCredits()
        {
            Ledger.AddAction(new GameAction { UT = 0, Type = GameActionType.FundsInitial, InitialFunds = 1000f });
            Ledger.AddAction(new GameAction { UT = 0, Type = GameActionType.ScienceInitial, InitialScience = 30f });
            Ledger.AddAction(Funds("K", 150, 10, 800f));
            Ledger.AddAction(Science("KS", 150, 11, 30f));
            StockShadowTakeBack.AddBreakForTesting(11, 100);
            Ledger.AddAction(Funds("N", 120, 20, 800f));
            Ledger.AddAction(Science("NS", 120, 21, 30f));
            Ledger.AddAction(new GameAction
            {
                UT = 160, CaptureSequence = 22, Type = GameActionType.FacilityUpgrade,
                FacilityId = "SpaceCenter/VehicleAssemblyBuilding", ToLevel = 1, FacilityCost = 1500f,
            });
            Ledger.AddAction(new GameAction
            {
                UT = 160, CaptureSequence = 23, Type = GameActionType.ScienceSpending, NodeId = "basicRocketry", Cost = 50f,
            });

            LedgerOrchestrator.RecalculateAndPatch(130, suppressSuspiciousDrawdownWarnings: true);
            Assert.Equal(1800.0, LedgerOrchestrator.Funds.GetRunningBalance(), 1);
            // 1800 now, the kept row adds nothing at 150, the upgrade takes 1500: 300.
            Assert.Equal(300.0, LedgerOrchestrator.Funds.GetProjectionMinBalance(), 1);
            // 60 now, the kept lab science adds nothing, the tech takes 50: 10.
            Assert.Equal(10.0, LedgerOrchestrator.Science.GetProjectionMinBalance(), 1);
        }

        // ------------------------------------------------------------------
        // The capture counter stays above every saved break
        // ------------------------------------------------------------------

        // catches: a cold load restarting the capture counter from the rows alone, below a
        // saved break whose rows a revert or a backwards load deleted, so a new row reads as
        // captured before that break.
        [Fact]
        public void ColdLoad_TheNextCaptureIsAboveEverySavedBreak()
        {
            Ledger.AddAction(Funds("a", 50, 4, 10f));
            Ledger.AddAction(Funds("b", 60, 10, 10f));
            StockShadowTakeBack.AddBreakForTesting(15, 30, "PlainRewind");
            StockShadowTakeBack.AddBreakForTesting(20, 40, "StockRevert");
            StockShadowTakeBack.AddBreakForTesting(12, 35, "QuickloadFlight");
            ConfigNode node = Ledger.BuildSaveNode();

            Ledger.ResetForTesting();
            Assert.True(Ledger.LoadFromNode(node));

            Assert.Equal(20, CaptureSequence.CurrentHighWater());
            Assert.Equal(21, CaptureSequence.Next());
            Assert.Equal(0, CaptureSequence.MaxBreakHighWater(null));
            Assert.Equal(20, CaptureSequence.MaxBreakHighWater(StockShadowTakeBack.Breaks));
        }

        // catches: the review's sequence. A rewind keeps mission income K at 1000; a flight
        // launched at 900 is reverted (its rows pruned, a break recorded at its high water);
        // the save is reloaded cold and the flight paid again after 1000. A counter restarted
        // from the rows puts the repeat on the rewind's timeline, not the revert's, so it reads
        // as an abandoned future: no take-back, and stock keeps both payments.
        [Fact]
        public void RevertThenColdReload_ARepeatIsOnTheCurrentTimeline_AndTakenBack()
        {
            GameAction kept = Funds("K", 1000, 5, 800f);
            Ledger.AddAction(kept);
            // The rewound timeline went on to UT 1200 (a science row of another reason), so the
            // repeat at 1100 is before its last moment and counted once.
            Ledger.AddAction(Science("late", 1200, 4, 1f, "OldTimelineActivity"));
            Assert.True(StockShadowTakeBack.NoteLoad(LoadKind.PlainRewind, 500, CaptureSequence.CurrentHighWater()));
            Assert.Equal(0, LiveOnlyIncome.DropAfterTimeTravelLoad(LoadKind.PlainRewind, 500));

            // The flight launched at 900 captures ten rows, then is reverted.
            var flight = new List<GameAction>();
            for (int i = 0; i < 10; i++)
            {
                GameAction r = Funds(null, 950 + i, 0, 1f, "FlightReason");
                Ledger.AddAction(r);
                flight.Add(r);
            }
            long flightHigh = flight[flight.Count - 1].CaptureSequence;
            Assert.True(StockShadowTakeBack.NoteLoad(LoadKind.StockRevert, 900, CaptureSequence.CurrentHighWater()));
            Assert.Equal(10, LiveOnlyIncome.DropAfterTimeTravelLoad(LoadKind.StockRevert, 900, id => id == "K" || id == "late"));
            Assert.DoesNotContain(Ledger.Actions, a => a.IncomeReason == "FlightReason");

            // Save, quit, cold reload.
            ConfigNode node = Ledger.BuildSaveNode();
            Ledger.ResetForTesting();
            StockShadowTakeBack.ResetForTesting();
            Assert.True(Ledger.LoadFromNode(node));
            Assert.Equal(2, StockShadowTakeBack.Breaks.Count);

            // Relaunch: the mod pays the same mission again after the kept row's UT.
            GameAction repeat = Funds("R", 1100, 0, 800f);
            Ledger.AddAction(repeat);
            Assert.True(repeat.CaptureSequence > flightHigh);
            Assert.Equal(2, LiveOnlyIncome.TimelineOf(repeat.CaptureSequence, StockShadowTakeBack.BreakList));

            Assert.Equal(800.0, WalkFunds(null, Ledger.Actions.ToArray()), 3);
            var d = Of(LiveOnlyIncome.DecideAbsorb(RecalculationEngine.SortActions(Ledger.Actions.ToList()),
                StockShadowTakeBack.BreakList, StockShadowTakeBack.EligibleFromCaptureSequence), repeat);
            Assert.True(d.OnCurrentTimeline);
            Assert.Equal(800.0, d.TakeBack, 6);
            Assert.Equal(800f, repeat.TakeBackFunds);
            // The old take-back witness reads the same counter: K is forgotten for the repeat.
            Assert.True(StockShadowTakeBack.IsWitnessForgotten(IdentityWitness.Of(kept, "K"), repeat.CaptureSequence));
        }

        // ------------------------------------------------------------------
        // Count it once up to the left timeline's last moment (question 1, default (b))
        // ------------------------------------------------------------------

        // catches: the count-once capping a payment dated after the left timeline's last
        // moment (income that timeline never had), or not capping the repeat before it.
        // Day = 1 UT here. Kept 800 at day 10, rewind to day 5 from a timeline whose last
        // recorded moment is day 20; the replay pays 500 on day 12 and an unrelated 300 under
        // the same reason on day 40.
        [Fact]
        public void PastTheLeftTimelinesLastMoment_IncomeIsPaidInFull()
        {
            StockShadowTakeBack.SetEligibleFromForTesting(1);
            StockShadowTakeBack.AddBreakForTesting(5, 5, "PlainRewind", 20);
            var kept = Funds("K", 10, 5, 800f);
            var repeat = Funds("N", 12, 20, 500f);
            var later = Funds("L", 40, 30, 300f);

            Assert.Equal(1100.0, WalkFunds(null, kept, repeat, later), 3);
            Assert.Equal(500f, repeat.LiveOnlyAbsorbed);
            Assert.Equal(500f, repeat.TakeBackFunds);
            Assert.Equal(0f, later.LiveOnlyAbsorbed);
            Assert.Equal(0f, later.TakeBackFunds);
            Assert.Equal(0f, kept.LiveOnlyAbsorbed);

            // A repeat itself dated after that moment is paid in full too.
            var lateRepeat = Funds("N2", 25, 20, 500f);
            Assert.Equal(1300.0, WalkFunds(null, kept, lateRepeat), 3);
            Assert.Equal(0f, lateRepeat.LiveOnlyAbsorbed);
        }

        // catches: a break an older build recorded (no last moment) read as a horizon at 0,
        // paying everything in full, instead of the no-limit rule.
        [Fact]
        public void OldSaveBreak_WithoutTheLastMoment_KeepsTheNoLimitRule()
        {
            var node = new ConfigNode("LEDGER");
            node.AddValue(StockShadowTakeBack.EligibleFromKey, "1");
            node.AddValue(StockShadowTakeBack.TimelineBreakKey, "5 5 PlainRewind");
            StockShadowTakeBack.LoadFrom(node, "old-save");
            Assert.Single(StockShadowTakeBack.Breaks);
            Assert.Null(StockShadowTakeBack.Breaks[0].LastMomentUT);

            var kept = Funds("K", 10, 5, 800f);
            var repeat = Funds("N", 12, 20, 500f);
            var later = Funds("L", 40, 30, 300f);
            Assert.Equal(800.0, WalkFunds(null, kept, repeat, later), 3);
            Assert.Equal(300f, later.LiveOnlyAbsorbed);
        }

        // catches: the last moment lost on a save and reload, or written so an older build's
        // reader (the first three tokens) misreads the break.
        [Fact]
        public void LastMoment_RoundTripsAsAnAdditiveFourthToken()
        {
            StockShadowTakeBack.AddBreakForTesting(5, 5, "PlainRewind", 20.25);
            StockShadowTakeBack.AddBreakForTesting(9, 7, "StockRevert");
            var node = new ConfigNode("LEDGER");
            StockShadowTakeBack.SaveInto(node);
            string[] values = node.GetValues(StockShadowTakeBack.TimelineBreakKey);
            Assert.Equal("5 5 PlainRewind 20.25", values[0]);
            Assert.Equal("9 7 StockRevert", values[1]);

            StockShadowTakeBack.ResetForTesting();
            StockShadowTakeBack.LoadFrom(node, "round-trip");
            Assert.Equal(20.25, StockShadowTakeBack.Breaks[0].LastMomentUT);
            Assert.Equal("PlainRewind", StockShadowTakeBack.Breaks[0].Kind);
            Assert.Null(StockShadowTakeBack.Breaks[1].LastMomentUT);

            var bad = new ConfigNode("LEDGER");
            bad.AddValue(StockShadowTakeBack.TimelineBreakKey, "5 5 PlainRewind NaN");
            bad.AddValue(StockShadowTakeBack.TimelineBreakKey, "6 6 PlainRewind x");
            StockShadowTakeBack.LoadFrom(bad, "bad-last-moment");
            Assert.Equal(2, StockShadowTakeBack.Breaks.Count);
            Assert.All(StockShadowTakeBack.Breaks, b => Assert.Null(b.LastMomentUT));
        }

        // catches: the break's last moment read from the wrong rows (another timeline's, or
        // the clock the load wound back to), or below the UT the left timeline started at.
        [Fact]
        public void NoteLoad_RecordsTheLeftTimelinesLastCaptureMoment()
        {
            // Timeline 0 reached 135 (a row captured then, dated 25).
            Ledger.AddAction(Funds("a", 30, 2, 1f, "X"));
            GameAction captured = Funds("b", 25, 3, 1f, "X");
            captured.CapturedUT = 135;
            Ledger.AddAction(captured);
            logLines.Clear();

            Assert.True(StockShadowTakeBack.NoteLoad(LoadKind.PlainRewind, 100, 3));
            Assert.Equal(135.0, StockShadowTakeBack.Breaks[0].LastMomentUT);
            Assert.Contains(logLines, l => l.Contains("[TakeBack]") && l.Contains("Timeline break recorded: kind=PlainRewind")
                && l.Contains("leftTimelineLastMoment=135"));

            // Timeline 1 started at 100 and reached 120: timeline 0's later row is not its own.
            Ledger.AddAction(Funds("c", 90, 4, 1f, "X"));
            Ledger.AddAction(Funds("d", 120, 8, 1f, "X"));
            Assert.True(StockShadowTakeBack.NoteLoad(LoadKind.StockRevert, 80, 10));
            Assert.Equal(120.0, StockShadowTakeBack.Breaks[1].LastMomentUT);

            // Timeline 2 started at 80 and recorded only a row dated 70 (a kept commit's UT):
            // its last moment is the UT it started at.
            Ledger.AddAction(Funds("e", 70, 12, 1f, "X"));
            Assert.True(StockShadowTakeBack.NoteLoad(LoadKind.QuickloadFlight, 60, 14));
            Assert.Equal(80.0, StockShadowTakeBack.Breaks[2].LastMomentUT);

            // A timeline that recorded nothing at all, the first one: unknown, no limit.
            StockShadowTakeBack.ResetForTesting();
            Ledger.ResetForTesting();
            Assert.True(StockShadowTakeBack.NoteLoad(LoadKind.PlainRewind, 100, 5));
            Assert.Null(StockShadowTakeBack.Breaks[0].LastMomentUT);
        }

        [Fact]
        public void LastCaptureMomentBetween_ReadsRowsAndEventsInsideTheWindowOnly()
        {
            var rows = new List<GameAction>
            {
                Funds("in", 10, 4, 1f), Funds("edge-low", 99, 3, 1f), Funds("edge-high", 15, 6, 1f),
                Funds("out", 98, 7, 1f), Funds("unsequenced", 97, -1, 1f), null,
            };
            var events = new List<GameStateEvent>
            {
                new GameStateEvent { ut = 18, captureSequence = 5 },
                new GameStateEvent { ut = 96, captureSequence = 0 },
                new GameStateEvent { ut = 95, captureSequence = 9 },
            };
            Assert.Equal(18.0, CaptureSequence.LastCaptureMomentBetween(rows, events, 3, 6), 6);
            Assert.Equal(15.0, CaptureSequence.LastCaptureMomentBetween(rows, null, 3, 6), 6);
            Assert.True(double.IsNaN(CaptureSequence.LastCaptureMomentBetween(rows, events, 20, 30)));
            Assert.True(double.IsNaN(CaptureSequence.LastCaptureMomentBetween(null, null, 0, 30)));
        }

        [Fact]
        public void ResolveLastMoment_AndIsOpenAt_Boundaries()
        {
            Assert.Equal(40.0, StockShadowTakeBack.ResolveLastMoment(40, 30));
            Assert.Equal(30.0, StockShadowTakeBack.ResolveLastMoment(20, 30));
            Assert.Equal(20.0, StockShadowTakeBack.ResolveLastMoment(20, double.NaN));
            Assert.Equal(30.0, StockShadowTakeBack.ResolveLastMoment(double.NaN, 30));
            Assert.Null(StockShadowTakeBack.ResolveLastMoment(double.NaN, double.NaN));

            var breaks = new List<TimelineBreak>
            {
                new TimelineBreak { CaptureHighWater = 5, UT = 5, LastMomentUT = 20 },
                new TimelineBreak { CaptureHighWater = 9, UT = 3 },
            };
            Assert.True(LiveOnlyIncome.IsOpenAt(20, 2, 0, breaks));
            Assert.False(LiveOnlyIncome.IsOpenAt(20.001, 2, 0, breaks));
            Assert.True(LiveOnlyIncome.IsOpenAt(99, 0, 0, breaks)); // its own timeline
            Assert.True(LiveOnlyIncome.IsOpenAt(99, 2, 1, breaks)); // last moment unknown
            Assert.True(LiveOnlyIncome.IsOpenAt(99, 0, 2, breaks)); // the current timeline
            Assert.True(LiveOnlyIncome.IsOpenAt(99, 0, 0, null));
        }

        // catches: a cheat row absorbed by the count-once (the cheat rule keeps every cheat
        // and replays it; no owner ruling counts a repeated cheat once).
        [Fact]
        public void CheatRows_AreNeverAbsorbed()
        {
            var kept = Funds("K", 150, 10, 800f, "Cheating");
            var repeat = Funds("N", 200, 20, 800f, "Cheating");
            Assert.Empty(Decide(Breaks((10, 100)), kept, repeat));
            StockShadowTakeBack.AddBreakForTesting(10, 100);
            Assert.Equal(1600.0, WalkFunds(null, kept, repeat), 3);
            Assert.False(LiveOnlyIncome.IsAbsorbRow(kept));
        }

        // catches: three timelines summed or one of them ignored: kept 800 (timeline 0), a
        // first replay 500 (timeline 1), a second replay 600 (timeline 2): the larger, 800.
        [Fact]
        public void ThreeTimelines_CreditTheLargest()
        {
            var t0 = Funds("T0", 1000, 10, 800f);
            var t1 = Funds("T1", 700, 20, 500f);
            var t2 = Funds("T2", 650, 30, 600f);
            var breaks = Breaks((10, 500), (20, 600));
            var ds = Decide(breaks, t0, t1, t2);
            Assert.DoesNotContain(ds, d => d.Row == t2);
            Assert.Equal(500.0, Of(ds, t1).Absorbed, 6);
            Assert.Equal(0.0, Of(ds, t1).TakeBack, 6);
            Assert.Equal(600.0, Of(ds, t0).Absorbed, 6);
            StockShadowTakeBack.AddBreakForTesting(10, 500);
            StockShadowTakeBack.AddBreakForTesting(20, 600);
            Assert.Equal(800.0, WalkFunds(null, t0, t1, t2), 3);
        }

        // catches: a row before the break's loaded UT treated as abandoned (both timelines
        // share it), or a row captured exactly at the break's high water read as after it.
        [Fact]
        public void TimelineMembership_Boundaries()
        {
            var breaks = Breaks((10, 100));
            Assert.Equal(0, LiveOnlyIncome.TimelineOf(10, breaks));
            Assert.Equal(1, LiveOnlyIncome.TimelineOf(11, breaks));
            Assert.Equal(0, LiveOnlyIncome.TimelineOf(0, breaks));
            Assert.Equal(0, LiveOnlyIncome.TimelineOf(5, null));
            Assert.Equal(2, LiveOnlyIncome.TimelineOf(31, Breaks((10, 100), (30, 90))));
            Assert.True(LiveOnlyIncome.IsOnTimeline(100, 0, 1, breaks));
            Assert.False(LiveOnlyIncome.IsOnTimeline(100.5, 0, 1, breaks));
            Assert.True(LiveOnlyIncome.IsOnTimeline(100.5, 0, 0, breaks));
            Assert.False(LiveOnlyIncome.IsOnTimeline(50, 1, 0, breaks));
            Assert.False(LiveOnlyIncome.IsOnTimeline(50, 0, 2, breaks));

            // Shared history: a row before the loaded UT credits once on both sides.
            var shared = Funds("S", 90, 5, 800f);
            var repeat = Funds("N", 200, 20, 800f);
            Assert.Empty(Decide(breaks, shared, repeat));
        }

        // catches: a take-back stamped on a row of an older era (stock's state for it is not
        // the walk's), or on a kept row stock never paid on this timeline.
        [Fact]
        public void TakeBack_OnlyForAnInEraRowStockPaidOnThisTimeline()
        {
            var kept = Funds("K", 150, 10, 800f);
            var repeat = Funds("N", 200, 20, 800f);
            var oldEra = LiveOnlyIncome.DecideAbsorb(
                RecalculationEngine.SortActions(new List<GameAction> { kept, repeat }), Breaks((10, 100)), 25);
            Assert.Equal(0.0, Of(oldEra, repeat).TakeBack, 6);
            Assert.Equal(800.0, Of(oldEra, repeat).Absorbed, 6);
            var noEra = LiveOnlyIncome.DecideAbsorb(
                RecalculationEngine.SortActions(new List<GameAction> { kept, repeat }), Breaks((10, 100)), 0);
            Assert.Equal(0.0, Of(noEra, repeat).TakeBack, 6);
            repeat.ParsekAuthored = true;
            Assert.Equal(0.0, Of(Decide(Breaks((10, 100)), kept, repeat), repeat).TakeBack, 6);
        }

        // catches: the count-once skipped for science or reputation, or reputation compared
        // after the curve (the ruling compares what the mod paid, nominal).
        [Fact]
        public void ScienceAndReputation_AreCountedOnceToo()
        {
            StockShadowTakeBack.SetEligibleFromForTesting(1);
            var keptSci = Science("KS", 150, 10, 30f);
            var keptRep = Rep("KR", 150, 11, 10f);
            StockShadowTakeBack.AddBreakForTesting(11, 100);
            var newSci = Science("NS", 200, 20, 20f);
            var newRep = Rep("NR", 200, 21, 25f);
            var actions = Seeds();
            actions.AddRange(new[] { keptSci, keptRep, newSci, newRep });
            RecalculationEngine.Recalculate(modules, actions);

            Assert.Equal(30.0, science.GetRunningScience(), 3);
            Assert.Equal(20f, newSci.LiveOnlyAbsorbed);
            Assert.Equal(20f, newSci.TakeBackScience);
            Assert.Equal(10f, newRep.LiveOnlyAbsorbed);
            Assert.Equal(10f, newRep.TakeBackRep);
            // Nominal 10 + nominal 15 through the curve: the same as one nominal 25 earning.
            var alone = Seeds();
            alone.Add(Rep("A", 150, 1, 25f, "Other"));
            var repAlone = new ReputationModule();
            var m2 = new RecalculationModuleSet();
            m2.Register(repAlone, RecalculationModuleSet.ModuleTier.SecondTier);
            RecalculationEngine.Recalculate(m2, alone);
            Assert.Equal((double)repAlone.GetRunningRep(), (double)rep.GetRunningRep(), 2);
        }

        // catches: a decision that is not logged, or logged without its reason, currency and
        // amounts.
        [Fact]
        public void Apply_LogsOneInfoPerDecision()
        {
            StockShadowTakeBack.SetEligibleFromForTesting(1);
            var kept = Funds("K", 150, 10, 800f);
            var repeat = Funds("N", 200, 20, 1000f);
            StockShadowTakeBack.AddBreakForTesting(10, 100);
            logLines.Clear();
            WalkFunds(null, kept, repeat);
            Assert.Single(logLines, l => l.Contains("[INFO][LiveOnlyIncome]") && l.Contains("Counted once:")
                && l.Contains("reason=Mission currency=funds row=N ut=200 role=new timeline=1 amount=1000")
                && l.Contains("otherTimelineTotal=800") && l.Contains("credited=200 absorbed=800 takeBack=800"));
            Assert.Contains(logLines, l => l.Contains("[Funds]") && l.Contains("Stock shadow: FundsEarning id=N")
                && l.Contains("counted once"));
        }

        // ------------------------------------------------------------------
        // The pool, end to end: pay, rewind, pay again, warp past
        // ------------------------------------------------------------------

        private double Patch(List<GameAction> ledger, double now, double live)
        {
            RecalculationEngine.Recalculate(modules, ledger.ToList(), now);
            var state = StockPoolReference.Funds;
            List<StockPoolRow> rows = StockPoolReference.BuildRows(
                StockPool.Funds, ledger, funds.GetRowEffects(), funds.GetTakeBackDeltas());
            double min = funds.GetProjectionMinBalance();
            StockPoolMeasurement m = StockPoolReference.Measure(state, rows, now, live, 0.0, false, 0.01, min,
                new HashSet<string>(ledger.Select(a => a.ActionId), StringComparer.Ordinal), clampAtZero: true);
            Assert.Equal(0.0, m.Adjustment, 3);
            double write = m.GapAdopted
                ? live
                : StockPoolReference.ResolveCurrencyWriteTarget(min, funds.GetRunningBalance(), live, false, m.Adjustment);
            StockPoolReference.Commit(state, rows, m, write, 0.0);
            return write;
        }

        // The live sequence a lane would fly: a mission pays 800 at UT 150; Rewind to Launch
        // to UT 100 (the save's pool 1000); the mission pays again (repeat) before or after the
        // old UT; past both UTs the pool holds 1000 plus the larger of the two, never the sum.
        [Theory]
        [InlineData(120.0, 500.0, 1800.0)]
        [InlineData(120.0, 1000.0, 2000.0)]
        [InlineData(170.0, 500.0, 1800.0)]
        [InlineData(170.0, 800.0, 1800.0)]
        [InlineData(170.0, 1000.0, 2000.0)]
        public void PayRewindPayAgain_ThePoolHoldsTheLargerAmount(double repeatUT, double repeatAmount, double end)
        {
            StockShadowTakeBack.SetEligibleFromForTesting(1);
            var ledger = new List<GameAction>
            {
                new GameAction { ActionId = "seedF", UT = 0, Type = GameActionType.FundsInitial, InitialFunds = 1000f },
            };
            double live = Patch(ledger, 1, 1000);
            live = Patch(ledger, 100, live);
            var atSave = new ConfigNode("PARSEK");
            StockPoolReference.SaveTo(atSave);

            ledger.Add(Funds("K", 150, 10, 800f));
            live += 800;
            live = Patch(ledger, 151, live);
            Assert.Equal(1800.0, live, 3);

            // Rewind to UT 100: stock's pool is the save's, the reference the save's.
            StockShadowTakeBack.AddBreakForTesting(10, 100);
            StockPoolReference.ResetForTesting();
            StockPoolReference.LoadFrom(atSave, "test-rewind");
            live = 1000;
            live = Patch(ledger, 100, live);
            Assert.Equal(1000.0, live, 3);

            if (repeatUT > 150)
            {
                live = Patch(ledger, 160, live);
                Assert.Equal(1800.0, live, 3);
            }
            ledger.Add(Funds("N", repeatUT, 20, (float)repeatAmount));
            live += repeatAmount;
            live = Patch(ledger, repeatUT + 1, live);
            live = Patch(ledger, 200, live);
            Assert.Equal(end, live, 3);
            live = Patch(ledger, 300, live);
            Assert.Equal(end, live, 3);
        }
    }
}
