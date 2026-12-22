using System;
using System.Collections.Generic;
using System.Linq;
using Parsek.Patches;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Owner ruling 2026-12-11 (todo CHEAT-REAPPLY-ON-TIMELINE-TRAVEL): a debug-menu cheat row
    /// (reason <c>Cheating</c>: a currency change, a debug-menu contract completion with its
    /// strategy legs, a Create kerbal) is kept on Parsek's own time travel (a Rewind or Warp
    /// back, a Re-Fly start, a Discard Re-fly) and re-applied when the clock reaches it; a
    /// stock revert and an unannounced backwards load drop only a cheat made after the loaded
    /// state was saved (judged by the rows that state held, never by UT), a cold load reads the
    /// save's own ledger. Mission and mod income follow the same keep rule (owner ruling
    /// 2026-12-11 "keep it, count it once", <see cref="ModIncomeKeepCountOnceTests"/>).
    /// A re-applied cheat loss stops at 0 and is not held for in advance (ruling Q3).
    /// </summary>
    [Collection("Sequential")]
    public class CheatReapplyOnTimelineTravelTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();
        private readonly RecalculationModuleSet modules = new RecalculationModuleSet();
        private int dialogCount;

        public CheatReapplyOnTimelineTravelTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.VerboseOverrideForTesting = true;
            GameStateStore.SuppressLogging = true;
            RecordingStore.SuppressLogging = true;
            KspStatePatcher.SuppressUnityCallsForTesting = true;
            KspStatePatcher.AllowNegativeCurrencyProviderForTesting = () => false;
            GameStateStore.ResetForTesting();
            MilestoneStore.ResetForTesting();
            RecordingStore.ResetForTesting();
            LedgerOrchestrator.ResetForTesting();
            GameStateRecorder.ResetForTesting();
            StockPoolReference.ResetForTesting();
            StockShadowTakeBack.ResetForTesting();
            EffectiveState.ResetCachesForTesting();
            CommittedFutureIndexCache.ResetForTesting();
            CheatLedgerScope.ResetForTesting();
            ContractDebugCompleteCallerScopePatch.ResetForTesting();
            CommittedFutureIndexCache.NowUtProviderForTesting = () => 100.0;
            CommittedActionDialog.TestHookForTesting = (action, reason, detail) => dialogCount++;
        }

        public void Dispose()
        {
            ParsekScenario.SetFlightEntryLedgerActionIdsForTesting(null);
            ParsekScenario.SetPrelaunchEntryLedgerActionIdsForTesting(null);
            CommittedActionDialog.TestHookForTesting = null;
            CheatLedgerScope.ResetForTesting();
            ContractDebugCompleteCallerScopePatch.ResetForTesting();
            CommittedFutureIndexCache.ResetForTesting();
            EffectiveState.ResetCachesForTesting();
            LedgerOrchestrator.ResetForTesting();
            GameStateRecorder.ResetForTesting();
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

        private const string Debug = "Cheating";

        // ------------------------------------------------------------------
        // The table: every load kind x every live-only row kind
        // ------------------------------------------------------------------

        private sealed class RowSet
        {
            internal GameAction CheatGainBefore, CheatGain, CheatFundsLoss, CheatScienceLoss, CheatRepLoss;
            internal GameAction DebugContract, DebugContractLeg, MadeKerbal, Mission, Mod;

            internal IEnumerable<GameAction> All => new[]
            {
                CheatGainBefore, CheatGain, CheatFundsLoss, CheatScienceLoss, CheatRepLoss,
                DebugContract, DebugContractLeg, MadeKerbal, Mission, Mod,
            };

            internal IEnumerable<GameAction> CheatsAfter => new[]
            {
                CheatGain, CheatFundsLoss, CheatScienceLoss, CheatRepLoss, DebugContract, DebugContractLeg, MadeKerbal,
            };
        }

        private static RowSet AddRows()
        {
            var set = new RowSet
            {
                CheatGainBefore = LiveOnlyIncome.BuildCheatChangeRow(StockPool.Funds, 1000, 50),
                CheatGain = LiveOnlyIncome.BuildCheatChangeRow(StockPool.Funds, 5000, 150),
                CheatFundsLoss = LiveOnlyIncome.BuildCheatChangeRow(StockPool.Funds, -2000, 155),
                CheatScienceLoss = LiveOnlyIncome.BuildCheatChangeRow(StockPool.Science, -10, 160),
                CheatRepLoss = LiveOnlyIncome.BuildCheatChangeRow(StockPool.Reputation, -3, 170),
                DebugContract = new GameAction
                {
                    UT = 180, Type = GameActionType.ContractComplete, ContractId = "c-debug",
                    FundsReward = 12000f, RepReward = 5f, ScienceReward = 2f, IncomeReason = Debug,
                },
                MadeKerbal = CheatKerbalCreation.BuildRow("Made Kerman", "Pilot", "Male", 2, 0.5f, 0.5f, false, false, 190),
                Mission = new GameAction
                {
                    UT = 195, Type = GameActionType.FundsEarning, FundsAwarded = 300f,
                    FundsSource = FundsEarningSource.Other, IncomeReason = "Mission",
                },
                Mod = new GameAction
                {
                    UT = 196, Type = GameActionType.FundsEarning, FundsAwarded = 400f,
                    FundsSource = FundsEarningSource.Other, IncomeReason = "SomeModReason",
                },
            };
            Ledger.AddAction(set.DebugContract);
            set.DebugContractLeg = new GameAction
            {
                UT = 180, Type = GameActionType.ReputationEarning, NominalRep = 2f,
                RepSource = ReputationSource.Strategy, IncomeReason = Debug,
                ConversionCause = new ConversionCause
                {
                    Type = GameActionType.ContractComplete, SourcePool = StockPool.Funds, Key = "c-debug",
                }.Format(),
            };
            foreach (GameAction row in set.All)
                if (row != set.DebugContract)
                    Ledger.AddAction(row);
            return set;
        }

        // catches: a cheat row dropped on Parsek's own time travel, a cheat kept on a stock
        // revert or a quickload with no held set, mission or mod income judged apart from a
        // cheat (owner ruling 2026-12-11, "keep it, count it once"), a
        // contract completion and its strategy leg judged apart, or a row on or before the
        // loaded UT dropped.
        [Theory]
        [InlineData("Cold", false, false)]
        [InlineData("InSessionOther", false, false)]
        [InlineData("PlainRewind", false, false)]
        [InlineData("ReFlyStart", false, false)]
        [InlineData("DiscardReFly", false, false)]
        [InlineData("StockRevert", true, true)]
        [InlineData("QuickloadFlight", true, true)]
        public void EveryLoadKind_x_EveryLiveOnlyRowKind(string kindName, bool dropsCheats, bool dropsOtherIncome)
        {
            var kind = (LoadKind)Enum.Parse(typeof(LoadKind), kindName);
            RowSet rows = AddRows();
            logLines.Clear();

            int dropped = LiveOnlyIncome.DropAfterTimeTravelLoad(kind, 100);

            foreach (GameAction cheat in rows.CheatsAfter)
            {
                Assert.Equal(dropsCheats, LiveOnlyIncome.ShouldDropOnLoad(cheat, kind, 100, null));
                Assert.Equal(!dropsCheats, Ledger.Actions.Contains(cheat));
            }
            foreach (GameAction other in new[] { rows.Mission, rows.Mod })
            {
                Assert.Equal(dropsOtherIncome, LiveOnlyIncome.ShouldDropOnLoad(other, kind, 100, null));
                Assert.Equal(!dropsOtherIncome, Ledger.Actions.Contains(other));
            }
            Assert.Contains(rows.CheatGainBefore, Ledger.Actions);
            Assert.Equal((dropsCheats ? 7 : 0) + (dropsOtherIncome ? 2 : 0), dropped);

            Assert.Equal(dropsCheats, dropsOtherIncome);
            bool keepsCheats = LiveOnlyIncome.IsTimelineTravelLoad(kind);
            Assert.Equal(keepsCheats, StockShadowTakeBack.IsTimeTravelLoad(kind) && !dropsCheats);
            if (keepsCheats)
            {
                string kept = logLines.Single(l => l.Contains("[INFO][LiveOnlyIncome]")
                    && l.Contains("Time-travel load kind=" + kind + " loadedUT=100: kept 7 cheat row(s) after it, "
                        + "re-applied when the clock reaches them: "));
                foreach (string named in new[]
                {
                    "FundsEarning@150", "FundsSpending@155", "ScienceSpending@160", "ReputationPenalty@170",
                    "ContractComplete@180", "ReputationEarning@180", "KerbalHire@190",
                })
                    Assert.Contains(named, kept);
                string keptIncome = logLines.Single(l => l.Contains("[INFO][LiveOnlyIncome]")
                    && l.Contains("Time-travel load kind=" + kind + " loadedUT=100: kept 2 mission or mod income "
                        + "row(s) after it, re-applied when the clock reaches them and counted once"));
                Assert.Contains("FundsEarning reason=Mission funds=300@195", keptIncome);
                Assert.Contains("FundsEarning reason=SomeModReason funds=400@196", keptIncome);
                Assert.DoesNotContain(logLines, l => l.Contains("dropped") && l.Contains("live-only income row(s)"));
            }
            else
            {
                Assert.DoesNotContain(logLines, l => l.Contains("cheat row(s) after it"));
            }
        }

        [Fact]
        public void IsCheatRow_ReadsTheReasonOnly_NeverTheType()
        {
            Assert.True(LiveOnlyIncome.IsCheatRow(new GameAction { Type = GameActionType.ContractComplete, IncomeReason = "Cheating" }));
            Assert.True(LiveOnlyIncome.IsCheatRow(new GameAction { Type = GameActionType.FundsSpending, IncomeReason = "Cheating" }));
            Assert.False(LiveOnlyIncome.IsCheatRow(new GameAction { Type = GameActionType.FundsEarning, IncomeReason = "Mission" }));
            Assert.False(LiveOnlyIncome.IsCheatRow(new GameAction { Type = GameActionType.FundsEarning, IncomeReason = "cheating" }));
            Assert.False(LiveOnlyIncome.IsCheatRow(new GameAction { Type = GameActionType.FundsEarning }));
            Assert.False(LiveOnlyIncome.IsCheatRow(null));
        }

        [Fact]
        public void FormatKeptRows_NamesTheFirstTwenty_AndCountsTheRest()
        {
            var rows = new List<GameAction>();
            for (int i = 0; i < 23; i++)
                rows.Add(new GameAction { Type = GameActionType.FundsEarning, UT = 100.5 + i });
            string text = LiveOnlyIncome.FormatKeptRows(rows);
            Assert.StartsWith("FundsEarning@100.5, FundsEarning@101.5", text);
            Assert.Contains("FundsEarning@119.5", text);
            Assert.DoesNotContain("FundsEarning@120.5", text);
            Assert.EndsWith(" (+3 more)", text);
            Assert.Equal("(none)", LiveOnlyIncome.FormatKeptRows(null));
        }

        // catches: the Re-Fly start's second pass (on the restored bundle) dropping the cheat
        // or the mission income the in-session pass kept.
        [Fact]
        public void ReFlyBundleRestore_KeepsTheCheat_AndMissionIncome()
        {
            RowSet rows = AddRows();
            Assert.Equal(0, LiveOnlyIncome.DropAfterReFlyBundleRestore(100, 120));
            foreach (GameAction cheat in rows.CheatsAfter)
                Assert.Contains(cheat, Ledger.Actions);
            Assert.Contains(rows.Mission, Ledger.Actions);
            Assert.Contains(rows.Mod, Ledger.Actions);
            Assert.Contains(logLines, l => l.Contains("Time-travel load kind=ReFlyStart loadedUT=100: kept 2 mission or mod income row(s)"));
            Assert.Contains(logLines, l => l.Contains("Time-travel load kind=ReFlyStart loadedUT=100: kept 7 cheat row(s)"));
        }

        // ------------------------------------------------------------------
        // A revert or a backwards load judges a cheat by when it was made
        // ------------------------------------------------------------------

        private static ConfigNode SaveNodeOfTheLedgerNow()
        {
            var scenario = new ConfigNode("SCENARIO");
            scenario.AddNode(ParsekScenario.GameStateNodeName).AddNode(Ledger.BuildSaveNode());
            return scenario;
        }

        // catches (review of 9e5c19a4e7, blocker): a stock revert judging a cheat by UT alone,
        // so a cheat an earlier rewind kept is deleted by a revert to a launch dated before it;
        // and the mirror, a cheat the reverted flight made surviving the revert. Revert-to-editor
        // reads the prelaunch set, Revert-to-Launch the launch set.
        [Theory]
        [InlineData("Launch")]
        [InlineData("Prelaunch")]
        public void StockRevert_KeepsACheatAnEarlierRewindKept_DropsOneTheRevertedFlightMade(string revertKindName)
        {
            var revertKind = (RevertKind)Enum.Parse(typeof(RevertKind), revertKindName);
            GameAction cheat = LiveOnlyIncome.BuildCheatChangeRow(StockPool.Funds, 5000, 150);
            Ledger.AddAction(cheat);
            Assert.Equal(0, LiveOnlyIncome.DropAfterTimeTravelLoad(LoadKind.PlainRewind, 100));
            Assert.Contains(cheat, Ledger.Actions);

            // Launch again at UT 120: the revert target holds the kept cheat. The other set
            // stays empty, so reading the wrong one drops it.
            HashSet<string> atEntry = ParsekScenario.CollectLedgerActionIds(Ledger.Actions);
            if (revertKind == RevertKind.Prelaunch)
                ParsekScenario.SetPrelaunchEntryLedgerActionIdsForTesting(atEntry);
            else
                ParsekScenario.SetFlightEntryLedgerActionIdsForTesting(atEntry);
            HashSet<string> other = new HashSet<string>();
            if (revertKind == RevertKind.Prelaunch)
                ParsekScenario.SetFlightEntryLedgerActionIdsForTesting(other);
            else
                ParsekScenario.SetPrelaunchEntryLedgerActionIdsForTesting(other);

            GameAction flightCheat = LiveOnlyIncome.BuildCheatChangeRow(StockPool.Funds, 700, 130);
            GameAction flightMission = new GameAction
            {
                UT = 131, Type = GameActionType.FundsEarning, FundsAwarded = 300f,
                FundsSource = FundsEarningSource.Other, IncomeReason = "Mission",
            };
            Ledger.AddAction(flightCheat);
            Ledger.AddAction(flightMission);
            logLines.Clear();

            Func<string, bool> held = ParsekScenario.ResolveRowsHeldByLoadedState(
                LoadKind.StockRevert, revertKind, null);
            Assert.NotNull(held);
            Assert.Equal(2, LiveOnlyIncome.DropAfterTimeTravelLoad(LoadKind.StockRevert, 120, held));

            Assert.Contains(cheat, Ledger.Actions);
            Assert.DoesNotContain(flightCheat, Ledger.Actions);
            Assert.DoesNotContain(flightMission, Ledger.Actions);
            Assert.Contains(logLines, l => l.Contains("[INFO][LiveOnlyIncome]")
                && l.Contains("Time-travel load kind=StockRevert loadedUT=120: kept 1 cheat row(s) after it")
                && l.Contains("FundsEarning@150"));
            Assert.Contains(logLines, l => l.Contains("[Scenario]") && l.Contains("Live-only pass: rows held")
                && l.Contains("source=revert-target-" + revertKind));

            // The revert prune agrees: it keeps the same row.
            ParsekScenario.PruneRevertedFlightLedgerRows(120, revertKind == RevertKind.Prelaunch, revertKind);
            Assert.Contains(cheat, Ledger.Actions);
        }

        // catches (review of 9e5c19a4e7, blocker, F9 half): a backwards in-session load to a
        // save written after a rewind but dated before a kept cheat deleting it by UT; and the
        // mirror, a cheat made after that save surviving the load.
        [Fact]
        public void QuickloadFlight_KeepsACheatTheLoadedSaveHeld_DropsOneMadeAfterTheSave()
        {
            GameAction cheat = LiveOnlyIncome.BuildCheatChangeRow(StockPool.Funds, 5000, 150);
            Ledger.AddAction(cheat);
            Assert.Equal(0, LiveOnlyIncome.DropAfterTimeTravelLoad(LoadKind.PlainRewind, 100));

            ConfigNode quicksaveAt110 = SaveNodeOfTheLedgerNow();
            GameAction afterSave = LiveOnlyIncome.BuildCheatChangeRow(StockPool.Science, -10, 115);
            GameAction madeKerbal = CheatKerbalCreation.BuildRow(
                "Later Kerman", "Pilot", "Male", 2, 0.5f, 0.5f, false, false, 116);
            Ledger.AddAction(afterSave);
            Ledger.AddAction(madeKerbal);
            logLines.Clear();

            Func<string, bool> held = ParsekScenario.ResolveRowsHeldByLoadedState(
                LoadKind.QuickloadFlight, RevertKind.None, quicksaveAt110);
            Assert.NotNull(held);
            Assert.Equal(2, LiveOnlyIncome.DropAfterTimeTravelLoad(LoadKind.QuickloadFlight, 110, held));

            Assert.Contains(cheat, Ledger.Actions);
            Assert.DoesNotContain(afterSave, Ledger.Actions);
            Assert.DoesNotContain(madeKerbal, Ledger.Actions);
            Assert.Contains(logLines, l => l.Contains("Time-travel load kind=QuickloadFlight loadedUT=110: kept 1 cheat row(s)"));
            Assert.Contains(logLines, l => l.Contains("Live-only pass: rows held")
                && l.Contains("source=loaded-save-ledger"));
        }

        // catches: a missing held set read as "every row held" (an older save, a revert with
        // no remembered target), or a held set offered on a kind that does not use one.
        [Fact]
        public void HeldSet_Unknown_LeavesTheUtRule_AndOnlyRevertAndBackwardsLoadsHaveOne()
        {
            Assert.Null(ParsekScenario.CollectSavedLedgerActionIds(new ConfigNode("SCENARIO")));
            Assert.Null(ParsekScenario.CollectSavedLedgerActionIds(null));
            Assert.Null(ParsekScenario.ResolveRowsHeldByLoadedState(
                LoadKind.QuickloadFlight, RevertKind.None, new ConfigNode("SCENARIO")));
            Assert.Null(ParsekScenario.ResolveRowsHeldByLoadedState(LoadKind.StockRevert, RevertKind.Launch, null));
            foreach (LoadKind kind in new[]
            {
                LoadKind.Cold, LoadKind.PlainRewind, LoadKind.ReFlyStart, LoadKind.DiscardReFly, LoadKind.InSessionOther,
            })
                Assert.Null(ParsekScenario.ResolveRowsHeldByLoadedState(kind, RevertKind.Launch, SaveNodeOfTheLedgerNow()));

            GameAction cheat = LiveOnlyIncome.BuildCheatChangeRow(StockPool.Funds, 5000, 150);
            Ledger.AddAction(cheat);
            Assert.Equal(1, LiveOnlyIncome.DropAfterTimeTravelLoad(LoadKind.QuickloadFlight, 110, null));
            Assert.DoesNotContain(cheat, Ledger.Actions);
        }

        // catches: the held set judging mission or mod income apart from a cheat (owner ruling
        // 2026-12-11, "keep it, count it once": the same held rule), or a held row with no id
        // matching.
        [Fact]
        public void HeldSet_KeepsCheatsAndModIncomeAlike()
        {
            var mission = new GameAction
            {
                UT = 150, Type = GameActionType.FundsEarning, FundsAwarded = 300f,
                FundsSource = FundsEarningSource.Other, IncomeReason = "Mission", ActionId = "m1",
            };
            var cheat = LiveOnlyIncome.BuildCheatChangeRow(StockPool.Funds, 5000, 150);
            Func<string, bool> everything = id => true;
            Assert.False(LiveOnlyIncome.ShouldDropOnLoad(mission, LoadKind.QuickloadFlight, 100, null, everything));
            Assert.False(LiveOnlyIncome.ShouldDropOnLoad(mission, LoadKind.StockRevert, 100, null, everything));
            Assert.True(LiveOnlyIncome.ShouldDropOnLoad(mission, LoadKind.StockRevert, 100, null, id => false));
            Assert.False(LiveOnlyIncome.ShouldDropOnLoad(cheat, LoadKind.QuickloadFlight, 100, null, everything));
            Assert.False(LiveOnlyIncome.ShouldDropOnLoad(cheat, LoadKind.StockRevert, 100, null, everything));
            Assert.True(LiveOnlyIncome.ShouldDropOnLoad(cheat, LoadKind.StockRevert, 100, null, id => false));
            cheat.ActionId = null;
            Assert.False(LiveOnlyIncome.IsHeldByLoadedState(cheat, everything));
        }

        // ------------------------------------------------------------------
        // The walk re-applies a kept cheat at its own UT
        // ------------------------------------------------------------------

        private static GameAction VabUpgrade(double ut, float cost) => new GameAction
        {
            UT = ut, Type = GameActionType.FacilityUpgrade, FacilityId = "SpaceCenter/VehicleAssemblyBuilding",
            ToLevel = 1, FacilityCost = cost,
        };

        // catches: a kept cheat that does not fund a later committed purchase (the walk shows
        // a debt the timeline never had), or one applied before its own UT.
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void Walk_AKeptCheatFundsALaterCommittedUpgrade_ADroppedOneLeavesADebt(bool kept)
        {
            Ledger.AddAction(new GameAction { UT = 0, Type = GameActionType.FundsInitial, InitialFunds = 10000f });
            GameAction cheat = LiveOnlyIncome.BuildCheatChangeRow(StockPool.Funds, 50000, 200);
            Ledger.AddAction(cheat);
            Ledger.AddAction(VabUpgrade(300, 40000f));

            Assert.Equal(kept ? 0 : 1, LiveOnlyIncome.DropAfterTimeTravelLoad(
                kept ? LoadKind.PlainRewind : LoadKind.StockRevert, 100));
            Assert.Equal(kept, Ledger.Actions.Contains(cheat));

            LedgerOrchestrator.RecalculateAndPatch(150, suppressSuspiciousDrawdownWarnings: true);
            Assert.Equal(10000.0, LedgerOrchestrator.Funds.GetRunningBalance(), 1);
            Assert.Equal(kept ? 10000.0 : -30000.0, LedgerOrchestrator.Funds.GetProjectionMinBalance(), 1);
            Assert.Equal(kept ? 10000.0 : 0.0, LedgerOrchestrator.Funds.GetAvailableFunds(), 1);

            LedgerOrchestrator.RecalculateAndPatch(250, suppressSuspiciousDrawdownWarnings: true);
            Assert.Equal(kept ? 60000.0 : 10000.0, LedgerOrchestrator.Funds.GetRunningBalance(), 1);
            Assert.Equal(kept ? 20000.0 : -30000.0, LedgerOrchestrator.Funds.GetProjectionMinBalance(), 1);

            LedgerOrchestrator.RecalculateAndPatch(suppressSuspiciousDrawdownWarnings: true);
            Assert.Equal(kept ? 20000.0 : -30000.0, LedgerOrchestrator.Funds.GetProjectionMinBalance(), 1);
        }

        private double PatchFunds(List<GameAction> ledger, FundsModule funds, double now, double live,
            out StockPoolMeasurement m)
        {
            RecalculationEngine.Recalculate(modules, ledger.ToList(), now);
            var state = StockPoolReference.Funds;
            List<StockPoolRow> rows = StockPoolReference.BuildRows(
                StockPool.Funds, ledger, funds.GetRowEffects(), funds.GetTakeBackDeltas());
            double min = funds.GetProjectionMinBalance();
            m = StockPoolReference.Measure(state, rows, now, live, 0.0, false, 0.01, min,
                new HashSet<string>(ledger.Select(a => a.ActionId), StringComparer.Ordinal), clampAtZero: true);
            if (m.Adjustment != 0.0)
            {
                GameAction row = StockPoolReference.BuildAdjustmentRow(StockPool.Funds, m.Adjustment, now);
                ledger.Add(row);
                m.AdjustmentRow = row;
            }
            double write = m.GapAdopted
                ? live
                : StockPoolReference.ResolveCurrencyWriteTarget(min, funds.GetRunningBalance(), live, false, m.Adjustment);
            StockPoolReference.Commit(state, rows, m, write, 0.0);
            return write;
        }

        // catches: a kept cheat row stepped twice (once forgotten, once counted again) or
        // turned into an adjustment row when the clock reaches it after a plain rewind.
        [Fact]
        public void PoolReference_StepsAKeptCheatExactlyOnce_WhenTheClockReachesIt()
        {
            var funds = new FundsModule();
            modules.Clear();
            modules.Register(funds, RecalculationModuleSet.ModuleTier.SecondTier);
            var ledger = new List<GameAction>
            {
                new GameAction { ActionId = "seedF", UT = 0, Type = GameActionType.FundsInitial, InitialFunds = 10000f },
            };
            GameAction cheat = LiveOnlyIncome.BuildCheatChangeRow(StockPool.Funds, 50000, 200);
            cheat.CaptureSequence = 5;
            ledger.Add(cheat);

            // Played forward: the cheat was applied live at 200.
            StockPoolMeasurement m;
            double live = PatchFunds(ledger, funds, 210, 60000, out m);
            Assert.Equal(60000.0, live, 3);

            // The rewind loads the save's own reference (written before the cheat) and its pool.
            StockPoolReference.ResetForTesting();
            live = PatchFunds(ledger, funds, 100, 10000, out m);
            Assert.Equal(10000.0, live, 3);
            CountedRow ahead;
            Assert.True(!StockPoolReference.Funds.Counted.TryGetValue(cheat.ActionId, out ahead)
                || ahead.Stepped == 0.0);

            // The clock reaches the cheat: the write applies it (a row counted while it was
            // future carries Stepped 0, its effect reaches the pool through the write), once,
            // and no adjustment row follows.
            live = PatchFunds(ledger, funds, 250, live, out m);
            Assert.Equal(60000.0, live, 3);
            Assert.Equal(0.0, m.Adjustment);
            Assert.Equal(50000.0, StockPoolReference.Funds.Counted[cheat.ActionId].Effect, 3);
            Assert.Equal(0.0, StockPoolReference.Funds.Counted[cheat.ActionId].Stepped, 3);

            live = PatchFunds(ledger, funds, 260, live, out m);
            Assert.Equal(60000.0, live, 3);
            Assert.Equal(0.0, m.Adjustment);
            Assert.Equal(50000.0, StockPoolReference.Funds.Counted[cheat.ActionId].Effect, 3);
            Assert.Equal(0.0, StockPoolReference.Funds.Counted[cheat.ActionId].Stepped, 3);
            Assert.DoesNotContain(ledger, a => a.Type == GameActionType.StockPoolAdjustment);
        }

        // ------------------------------------------------------------------
        // The debug-menu contract completion kept as committed future
        // ------------------------------------------------------------------

        // catches: a kept debug completion that the committed future index does not see, that
        // the outcome mirror closes early or never closes, or that a second debug completion
        // before it can double.
        [Fact]
        public void KeptDebugCompletion_IsCommittedFuture_MirroredAtItsUT_AndASecondDebugCompletionIsRefused()
        {
            Guid id = Guid.NewGuid();
            var accept = new GameAction { UT = 10, Type = GameActionType.ContractAccept, ContractId = id.ToString() };
            var completion = new GameAction
            {
                UT = 300, Type = GameActionType.ContractComplete, ContractId = id.ToString(),
                FundsReward = 12000f, IncomeReason = Debug, CaptureSequence = 10,
            };
            Ledger.AddAction(accept);
            Ledger.AddAction(completion);

            Assert.Equal(0, LiveOnlyIncome.DropAfterTimeTravelLoad(LoadKind.PlainRewind, 100));
            Assert.Contains(completion, Ledger.Actions);

            var resolution = StockUiReservationPredicates.CommittedContractResolutionAfter(
                CommittedFutureIndexCache.Current, id.ToString(), 100);
            Assert.NotNull(resolution);
            Assert.Equal(CommittedFutureKind.ContractComplete, resolution.Kind);
            Assert.Equal(300.0, resolution.UT);

            var live = new List<KspStatePatcher.LiveContractEntry>
            {
                new KspStatePatcher.LiveContractEntry { Id = id, State = Contracts.Contract.State.Active, DateAccepted = 10 },
            };
            List<GameAction> rows = Ledger.Actions.ToList();
            var before = KspStatePatcher.PlanCommittedContractOutcomeClosures(live,
                CommittedMilestoneReach.CollectCommittedContractOutcomesAtOrBefore(rows, 250, null, out _), 250);
            Assert.Empty(before.ToRemove);
            var at = KspStatePatcher.PlanCommittedContractOutcomeClosures(live,
                CommittedMilestoneReach.CollectCommittedContractOutcomesAtOrBefore(rows, 300, null, out _), 300);
            Assert.Single(at.ToRemove);
            Assert.Equal(ContractTerminalOutcome.Completed, at.OutcomeById[id]);

            Assert.False(ContractDebugCompletePatch.ShouldAllowDebugCompletion(id.ToString(), "Orbit Kerbin"));
            Assert.Equal(1, dialogCount);
            Assert.Contains(logLines, l => l.Contains("[INFO][ContractDebugComplete]")
                && l.Contains("blocking debug-menu completion"));

            // A quickload to before it drops it instead: the contract is free again.
            Assert.Equal(1, LiveOnlyIncome.DropAfterTimeTravelLoad(LoadKind.QuickloadFlight, 100));
            CommittedFutureIndexCache.ResetForTesting();
            CommittedFutureIndexCache.NowUtProviderForTesting = () => 100.0;
            Assert.True(ContractDebugCompletePatch.ShouldAllowDebugCompletion(id.ToString(), "Orbit Kerbin"));
        }

        // ------------------------------------------------------------------
        // Ruling Q3: a re-applied cheat loss stops at 0 and is not held for in advance
        // ------------------------------------------------------------------

        // catches: a cheat loss read as a cost row (reserved ahead, or applied in full below 0).
        [Fact]
        public void CheatLosses_AreFloorLimited_NotCostRows()
        {
            GameAction fundsLoss = LiveOnlyIncome.BuildCheatChangeRow(StockPool.Funds, -500, 10);
            GameAction scienceLoss = LiveOnlyIncome.BuildCheatChangeRow(StockPool.Science, -5, 10);
            var purchase = new GameAction
            {
                UT = 10, Type = GameActionType.FundsSpending, FundsSpendingSource = FundsSpendingSource.Other, FundsSpent = 500f,
            };
            var tech = new GameAction { UT = 10, Type = GameActionType.ScienceSpending, NodeId = "basicRocketry", Cost = 5f };
            var strategyLeg = new GameAction
            {
                UT = 10, Type = GameActionType.FundsSpending, FundsSpent = 50f,
                FundsSpendingSource = FundsSpendingSource.StrategyConverter, IncomeReason = Debug,
            };

            Assert.True(FundsModule.IsLiveOnlyFundsLoss(fundsLoss));
            Assert.False(FundsModule.IsFundsCostRow(fundsLoss));
            Assert.True(FundsModule.IsFundsCostRow(purchase));
            Assert.True(FundsModule.IsFundsCostRow(strategyLeg));
            Assert.True(ScienceModule.IsLiveOnlyScienceLoss(scienceLoss));
            Assert.False(ScienceModule.IsScienceCostRow(scienceLoss));
            Assert.True(ScienceModule.IsScienceCostRow(tech));
            Assert.False(ReservedFloorPlan.IsAnyPoolCostRow(fundsLoss));
            Assert.False(ReservedFloorPlan.IsAnyPoolCostRow(scienceLoss));
            Assert.True(ReservedFloorPlan.IsAnyPoolCostRow(purchase));

            double delta; bool isCost, floorLimited;
            new FundsModule().ClassifyFloorRow(fundsLoss, out delta, out isCost, out floorLimited);
            Assert.Equal(-500.0, delta, 3);
            Assert.False(isCost);
            Assert.True(floorLimited);
            new ScienceModule().ClassifyFloorRow(scienceLoss, out delta, out isCost, out floorLimited);
            Assert.Equal(-5.0, delta, 3);
            Assert.False(isCost);
            Assert.True(floorLimited);

            Assert.False(new FundsModule().TryGetProjectionDelta(fundsLoss, out delta));
            Assert.True(new FundsModule().TryGetProjectionDelta(purchase, out delta));
            Assert.False(new ScienceModule().TryGetProjectionDelta(scienceLoss, out delta));
        }

        // catches: a re-applied cheat loss larger than the balance at its UT taking the pool
        // below 0 (a debt the timeline never had).
        [Fact]
        public void Funds_ReappliedCheatLoss_StopsAtZero()
        {
            var module = new FundsModule();
            module.Reset();
            module.ProcessAction(new GameAction { Type = GameActionType.FundsInitial, UT = 0, InitialFunds = 1000f });
            GameAction loss = LiveOnlyIncome.BuildCheatChangeRow(StockPool.Funds, -5000, 200);
            module.ProcessAction(loss);
            Assert.True(loss.Affordable);
            Assert.Equal(0.0, module.GetRunningBalance(), 6);
            Assert.Equal(4000.0, module.GetForgivenBelowZero(), 3);
            module.ProcessAction(new GameAction
            {
                Type = GameActionType.FundsEarning, UT = 210, FundsAwarded = 100f, FundsSource = FundsEarningSource.Other,
            });
            Assert.Equal(100.0, module.GetRunningBalance(), 3);
        }

        [Fact]
        public void Science_ReappliedCheatLoss_StopsAtZero()
        {
            var module = new ScienceModule();
            module.Reset();
            module.ProcessAction(new GameAction { Type = GameActionType.ScienceInitial, UT = 0, InitialScience = 3f });
            GameAction loss = LiveOnlyIncome.BuildCheatChangeRow(StockPool.Science, -10, 200);
            module.ProcessAction(loss);
            Assert.True(loss.Affordable);
            Assert.Equal(0.0, module.GetRunningScience(), 6);
        }

        // catches: a cheat loss stopped at the reserved floor of a committed cost later on the
        // timeline (held back as a debt) instead of applied in full down to stock's 0 clamp
        // (owner ruling Q3: as reputation's live-only loss, never floored). The shape the floor
        // needs: the purchase was captured first (seq 10, UT 400), the player went back and
        // cheated money away at UT 300 (seq 20).
        [Fact]
        public void Walk_ACheatLossBeforeACommittedCost_IsAppliedInFull_NotHeldAtTheFloor()
        {
            Ledger.AddAction(new GameAction { UT = 0, Type = GameActionType.FundsInitial, InitialFunds = 10000f });
            GameAction loss = LiveOnlyIncome.BuildCheatChangeRow(StockPool.Funds, -8000, 300);
            loss.CaptureSequence = 20;
            Ledger.AddAction(loss);
            Ledger.AddAction(new GameAction
            {
                UT = 400, Type = GameActionType.FundsSpending, FundsSpendingSource = FundsSpendingSource.Other,
                FundsSpent = 5000f, DedupKey = "solidBooster.v2", CaptureSequence = 10,
            });
            LedgerOrchestrator.RecalculateAndPatch(350, suppressSuspiciousDrawdownWarnings: true);

            double effect;
            Assert.True(LedgerOrchestrator.Funds.GetRowEffects().TryGetValue(loss.ActionId, out effect));
            Assert.Equal(-8000.0, effect, 3);
            Assert.DoesNotContain(logLines, l => l.Contains("Floor settle:") && l.Contains(loss.ActionId));
        }

        // catches: the science twin of the case above (a cheat science loss held at the floor
        // of a tech unlock captured first and dated later).
        [Fact]
        public void Walk_ACheatScienceLossBeforeACommittedTech_IsAppliedInFull_NotHeldAtTheFloor()
        {
            Ledger.AddAction(new GameAction { UT = 0, Type = GameActionType.ScienceInitial, InitialScience = 100f });
            GameAction loss = LiveOnlyIncome.BuildCheatChangeRow(StockPool.Science, -80, 300);
            loss.CaptureSequence = 20;
            Ledger.AddAction(loss);
            Ledger.AddAction(new GameAction
            {
                UT = 400, Type = GameActionType.ScienceSpending, NodeId = "basicRocketry", Cost = 50f,
                CaptureSequence = 10,
            });
            LedgerOrchestrator.RecalculateAndPatch(350, suppressSuspiciousDrawdownWarnings: true);

            double effect;
            Assert.True(LedgerOrchestrator.Science.GetRowEffects().TryGetValue(loss.ActionId, out effect));
            Assert.Equal(-80.0, effect, 3);
            Assert.DoesNotContain(logLines, l => l.Contains("Floor settle:") && l.Contains(loss.ActionId));
        }

        // catches: availability before a kept cheat loss reduced by it (reserved in advance),
        // which a real committed purchase of the same size does reduce.
        [Theory]
        [InlineData(true, 10000.0)]
        [InlineData(false, 2000.0)]
        public void Walk_AFutureCheatLossIsNotReserved_ACommittedPurchaseIs(bool cheat, double available)
        {
            Ledger.AddAction(new GameAction { UT = 0, Type = GameActionType.FundsInitial, InitialFunds = 10000f });
            Ledger.AddAction(cheat
                ? LiveOnlyIncome.BuildCheatChangeRow(StockPool.Funds, -8000, 300)
                : new GameAction
                {
                    UT = 300, Type = GameActionType.FundsSpending, FundsSpendingSource = FundsSpendingSource.Other,
                    FundsSpent = 8000f, DedupKey = "solidBooster.v2",
                });
            LedgerOrchestrator.RecalculateAndPatch(150, suppressSuspiciousDrawdownWarnings: true);
            Assert.Equal(available, LedgerOrchestrator.Funds.GetAvailableFunds(), 1);
        }
    }
}
