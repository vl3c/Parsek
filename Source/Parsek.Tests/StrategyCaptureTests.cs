using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// #439 Phase A: strategy lifecycle capture coverage. These tests exercise the
    /// pure-static detail builders, the converter branches, the recorder emitters
    /// (exercised directly with a reflectively-constructed <c>Strategies.Strategy</c>
    /// is not possible without a live KSP runtime -- see the skipped test below), and
    /// the classifier wiring. Harmony patch coverage itself is deferred to an in-game
    /// test: <c>Strategies.Strategy</c> requires a live <c>StrategyConfig</c> and
    /// PartLoader to construct, which xUnit cannot set up from scratch.
    ///
    /// Pattern copied from <c>MilestoneRewardCaptureTests</c>: log capture, shared
    /// static state resets in ctor/Dispose, <c>[Collection("Sequential")]</c>.
    /// </summary>
    [Collection("Sequential")]
    public class StrategyCaptureTests : IDisposable
    {
        private readonly RecalculationModuleSet modules = new RecalculationModuleSet();

        private readonly List<string> logLines = new List<string>();
        public StrategyCaptureTests()
        {
            // The walk row lines these tests read print only with ledgerTracing on.
            LedgerTrace.ForceEnabledForTesting = true;
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = false;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);

            GameStateStore.SuppressLogging = true;
            GameStateStore.ResetForTesting();
            LedgerOrchestrator.ResetForTesting();
            KspStatePatcher.SuppressUnityCallsForTesting = true;
            GameStateRecorder.ResetForTesting();
        }

        public void Dispose()
        {
            LedgerTrace.ForceEnabledForTesting = false;
            GameStateRecorder.ResetForTesting();
            LedgerOrchestrator.ResetForTesting();
            KspStatePatcher.ResetForTesting();
            GameStateStore.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        // ================================================================
        // Detail builders (pure static)
        // ================================================================

        [Fact]
        public void BuildStrategyActivateDetail_FormatsAsExpected()
        {
            string s = GameStateRecorder.BuildStrategyActivateDetail(
                title: "Unpaid Research Program",
                dept: "Science",
                factor: 0.25f,
                setupFunds: 7500f,
                setupSci: 0f,
                setupRep: 0f,
                sourceResource: StrategyResource.Reputation,
                targetResource: StrategyResource.Science);

            Assert.Contains("title=Unpaid Research Program", s);
            Assert.Contains("dept=Science", s);
            Assert.Contains("factor=0.25", s);
            Assert.Contains("source=Reputation", s);
            Assert.Contains("target=Science", s);
            Assert.Contains("setupFunds=7500", s);
            Assert.Contains("setupSci=0", s);
            Assert.Contains("setupRep=0", s);

            // Eight semicolon-separated fields, order-stable.
            Assert.Equal(7, s.Split(';').Length - 1);
        }

        [Fact]
        public void BuildStrategyActivateDetail_IncludesSciRepSetup()
        {
            logLines.Clear();

            string s = GameStateRecorder.BuildStrategyActivateDetail(
                title: "Aggressive Negotiations",
                dept: "Administration",
                factor: 0.3f,
                setupFunds: 25000f,
                setupSci: 12.5f,
                setupRep: 8f);

            Assert.Contains("setupFunds=25000", s);
            Assert.Contains("setupSci=12.5", s);
            Assert.Contains("setupRep=8", s);
            Assert.Empty(logLines);
        }

        [Fact]
        public void BuildStrategyActivateDetail_UsesInvariantCulture()
        {
            // 0.25 must stringify as "0.25", never "0,25" even on comma-locale hosts.
            string s = GameStateRecorder.BuildStrategyActivateDetail(
                title: "t", dept: "d",
                factor: 0.25f, setupFunds: 1000.5f, setupSci: 0.5f, setupRep: -1.75f);

            Assert.DoesNotContain(",", s);
            Assert.Contains("factor=0.25", s);
            Assert.Contains("setupFunds=1000.5", s);
            Assert.Contains("setupSci=0.5", s);
            Assert.Contains("setupRep=-1.75", s);
        }

        [Fact]
        public void BuildStrategyDeactivateDetail_FormatsAsExpected()
        {
            string s = GameStateRecorder.BuildStrategyDeactivateDetail(
                title: "Unpaid Research Program",
                dept: "Science",
                factor: 0.1f,
                activeDurationSec: 12345.5);

            Assert.Contains("title=Unpaid Research Program", s);
            Assert.Contains("dept=Science", s);
            Assert.Contains("factor=0.1", s);
            Assert.Contains("activeDurationSec=12345.5", s);
            Assert.DoesNotContain(",", s);
        }

        [Fact]
        public void BuildStrategyActivateDetail_NullInputs_ProduceEmptyFields()
        {
            string s = GameStateRecorder.BuildStrategyActivateDetail(
                title: null, dept: null,
                factor: 0f, setupFunds: 0f, setupSci: 0f, setupRep: 0f);

            // Null fields serialize as empty strings; the semicolon skeleton stays intact
            // so the converter's ExtractDetail can still index by key name.
            Assert.Contains("title=;", s);
            Assert.Contains("dept=;", s);
            Assert.Contains("source=Funds", s);
            Assert.Contains("target=Funds", s);
        }

        // ================================================================
        // Converter round-trip
        // ================================================================

        [Fact]
        public void ConvertStrategyActivated_ReturnsStrategyActivateAction()
        {
            var evt = new GameStateEvent
            {
                ut = 1234.0,
                eventType = GameStateEventType.StrategyActivated,
                key = "UnpaidResearchProgram",
                detail = GameStateRecorder.BuildStrategyActivateDetail(
                    "Unpaid Research Program", "Science",
                    factor: 0.25f, setupFunds: 7500f, setupSci: 0f, setupRep: 0f,
                    sourceResource: StrategyResource.Reputation,
                    targetResource: StrategyResource.Science)
            };

            var action = GameStateEventConverter.ConvertStrategyActivated(evt, "rec-1");

            Assert.Equal(GameActionType.StrategyActivate, action.Type);
            Assert.Equal("UnpaidResearchProgram", action.StrategyId);
            Assert.Equal(StrategyResource.Reputation, action.SourceResource);
            Assert.Equal(StrategyResource.Science, action.TargetResource);
            Assert.Equal(0.25f, action.Commitment);
            Assert.Equal(7500f, action.SetupCost);
            Assert.Equal(1234.0, action.UT);
            Assert.Equal("rec-1", action.RecordingId);
        }

        [Fact]
        public void ConvertStrategyActivated_ParsesSciRepSetupFromDetail()
        {
            logLines.Clear();

            var evt = new GameStateEvent
            {
                ut = 1234.0,
                eventType = GameStateEventType.StrategyActivated,
                key = "AggressiveNegotiations",
                detail = GameStateRecorder.BuildStrategyActivateDetail(
                    "Aggressive Negotiations", "Administration",
                    factor: 0.3f, setupFunds: 25000f, setupSci: 12.5f, setupRep: 8f)
            };

            var action = GameStateEventConverter.ConvertStrategyActivated(evt, "rec-1");

            Assert.Equal(25000f, action.SetupCost);
            Assert.Equal(12.5f, action.SetupScienceCost);
            Assert.Equal(8f, action.SetupReputationCost);
            Assert.Empty(logLines);
        }

        [Fact]
        public void ConvertStrategyDeactivated_ReturnsStrategyDeactivateAction()
        {
            var evt = new GameStateEvent
            {
                ut = 5000.0,
                eventType = GameStateEventType.StrategyDeactivated,
                key = "UnpaidResearchProgram",
                detail = GameStateRecorder.BuildStrategyDeactivateDetail(
                    "Unpaid Research Program", "Science",
                    factor: 0.25f, activeDurationSec: 3766.0)
            };

            var action = GameStateEventConverter.ConvertStrategyDeactivated(evt, "rec-1");

            Assert.Equal(GameActionType.StrategyDeactivate, action.Type);
            Assert.Equal("UnpaidResearchProgram", action.StrategyId);
            Assert.Equal(5000.0, action.UT);
            Assert.Equal("rec-1", action.RecordingId);
        }

        [Fact]
        public void ConvertStrategyActivated_MissingDetailFields_DefaultToZero()
        {
            // Resilience: a legacy or malformed StrategyActivated event whose detail
            // lacks factor/setupFunds must not throw; missing numeric fields default
            // to zero and the action still carries the strategy id.
            var evt = new GameStateEvent
            {
                ut = 100.0,
                eventType = GameStateEventType.StrategyActivated,
                key = "BarebonesStrategy",
                detail = "title=Barebones"
            };

            var action = GameStateEventConverter.ConvertStrategyActivated(evt, null);

            Assert.Equal(GameActionType.StrategyActivate, action.Type);
            Assert.Equal("BarebonesStrategy", action.StrategyId);
            Assert.Equal(StrategyResource.Funds, action.SourceResource);
            Assert.Equal(StrategyResource.Funds, action.TargetResource);
            Assert.Equal(0f, action.Commitment);
            Assert.Equal(0f, action.SetupCost);
        }

        [Fact]
        public void ConvertEvents_RoutesStrategyEvents()
        {
            // End-to-end: ConvertEvents dispatches both event types through the right
            // branches in ConvertEvent.
            var events = new List<GameStateEvent>
            {
                new GameStateEvent
                {
                    ut = 100.0,
                    eventType = GameStateEventType.StrategyActivated,
                    key = "StratA",
                    recordingId = "rec-e2e",
                    detail = GameStateRecorder.BuildStrategyActivateDetail(
                        "A", "Science", 0.1f, 5000f, 0f, 0f,
                        sourceResource: StrategyResource.Reputation,
                        targetResource: StrategyResource.Science)
                },
                new GameStateEvent
                {
                    ut = 200.0,
                    eventType = GameStateEventType.StrategyDeactivated,
                    key = "StratA",
                    recordingId = "rec-e2e",
                    detail = GameStateRecorder.BuildStrategyDeactivateDetail(
                        "A", "Science", 0.1f, 100.0)
                }
            };

            var actions = GameStateEventConverter.ConvertEvents(events, "rec-e2e", 0, 1000);

            Assert.Equal(2, actions.Count);
            Assert.Equal(GameActionType.StrategyActivate, actions[0].Type);
            Assert.Equal(GameActionType.StrategyDeactivate, actions[1].Type);
            Assert.Equal(StrategyResource.Reputation, actions[0].SourceResource);
            Assert.Equal(StrategyResource.Science, actions[0].TargetResource);
            Assert.Equal(5000f, actions[0].SetupCost);
        }

        // ================================================================
        // Save/load round-trip via GameStateEvent (SerializeInto / DeserializeFrom)
        // ================================================================

        [Fact]
        public void SerializeDeserialize_StrategyActivated_OmitsLegacyEpochOnWrite()
        {
            var original = new GameStateEvent
            {
                ut = 4242.25,
                eventType = GameStateEventType.StrategyActivated,
                key = "UnpaidResearchProgram",
                detail = GameStateRecorder.BuildStrategyActivateDetail(
                    "Unpaid Research Program", "Science",
                    factor: 0.25f, setupFunds: 7500f, setupSci: 0f, setupRep: 0f),
                recordingId = "rec-round-trip"
            };

            var node = new ConfigNode("EVENT");
            original.SerializeInto(node);
            var reloaded = GameStateEvent.DeserializeFrom(node);

            Assert.Null(node.GetValue("epoch"));
            Assert.Equal(original.eventType, reloaded.eventType);
            Assert.Equal(original.ut, reloaded.ut);
            Assert.Equal(original.key, reloaded.key);
            Assert.Equal(original.detail, reloaded.detail);
            Assert.Equal(original.recordingId, reloaded.recordingId);
        }

        [Fact]
        public void SerializeDeserialize_StrategyDeactivated_RoundTripsByteExact()
        {
            var original = new GameStateEvent
            {
                ut = 9999.0,
                eventType = GameStateEventType.StrategyDeactivated,
                key = "UnpaidResearchProgram",
                detail = GameStateRecorder.BuildStrategyDeactivateDetail(
                    "Unpaid Research Program", "Science",
                    factor: 0.25f, activeDurationSec: 5757.0)
            };

            var node = new ConfigNode("EVENT");
            original.SerializeInto(node);
            var reloaded = GameStateEvent.DeserializeFrom(node);

            Assert.Equal(original.eventType, reloaded.eventType);
            Assert.Equal(original.ut, reloaded.ut);
            Assert.Equal(original.key, reloaded.key);
            Assert.Equal(original.detail, reloaded.detail);
        }

        [Fact]
        public void RoundTrip_StrategyActivatedWithSciRepSetup_SurvivesSaveLoad()
        {
            logLines.Clear();

            var original = new GameAction
            {
                UT = 4242.25,
                Type = GameActionType.StrategyActivate,
                RecordingId = "rec-round-trip",
                StrategyId = "AggressiveNegotiations",
                Commitment = 0.3f,
                SetupCost = 25000f,
                SetupScienceCost = 12.5f,
                SetupReputationCost = 8f
            };

            var parent = new ConfigNode("ROOT");
            original.SerializeInto(parent);
            var reloaded = GameAction.DeserializeFrom(parent.GetNode("GAME_ACTION"));

            Assert.Equal(original.Type, reloaded.Type);
            Assert.Equal(original.UT, reloaded.UT);
            Assert.Equal(original.RecordingId, reloaded.RecordingId);
            Assert.Equal(original.StrategyId, reloaded.StrategyId);
            Assert.Equal(original.Commitment, reloaded.Commitment);
            Assert.Equal(original.SetupCost, reloaded.SetupCost);
            Assert.Equal(original.SetupScienceCost, reloaded.SetupScienceCost);
            Assert.Equal(original.SetupReputationCost, reloaded.SetupReputationCost);
            Assert.Empty(logLines);
        }

        [Fact]
        public void EnumValues_StrategyActivatedAndDeactivated_AppendedAt20And21()
        {
            // Append-only enum contract: existing saves with event ids 0-19 continue
            // to load, and any future additions must keep these two IDs fixed.
            Assert.Equal(20, (int)GameStateEventType.StrategyActivated);
            Assert.Equal(21, (int)GameStateEventType.StrategyDeactivated);
        }

        // ================================================================
        // Classifier (ClassifyAction) and reconciliation behavior
        // ================================================================

        [Fact]
        public void ClassifyAction_StrategyActivate_FundsLegPresent()
        {
            var a = new GameAction
            {
                Type = GameActionType.StrategyActivate,
                StrategyId = "S1",
                SetupCost = 7500f,
                UT = 100.0
            };

            var exp = LedgerOrchestrator.ClassifyAction(a);

            Assert.Equal(KscActionExpectationClassifier.KscReconcileClass.Untransformed, exp.Class);
            Assert.True(exp.FundsLeg.IsPresent);
            Assert.Equal(GameStateEventType.FundsChanged, exp.FundsLeg.EventType);
            Assert.Equal("StrategySetup", exp.FundsLeg.ExpectedReasonKey);
            Assert.Equal(-7500.0, exp.FundsLeg.ExpectedDelta);
        }

        [Fact]
        public void ClassifyAction_StrategyActivate_ZeroSetupCost_ShortCircuits()
        {
            var a = new GameAction
            {
                Type = GameActionType.StrategyActivate,
                StrategyId = "FreeStrat",
                SetupCost = 0f,
                SetupScienceCost = 0f,
                SetupReputationCost = 0f,
                UT = 100.0
            };
            var exp = LedgerOrchestrator.ClassifyAction(a);
            Assert.Equal(KscActionExpectationClassifier.KscReconcileClass.Untransformed, exp.Class);
            Assert.Equal(0, exp.LegCount);

            // Reconcile with an empty event stream -- must stay silent.
            LedgerOrchestrator.ReconcileKscAction(
                new List<GameStateEvent>(),
                new List<GameAction> { a },
                a,
                100.0);

            Assert.DoesNotContain(logLines, l => l.Contains("KSC reconciliation"));
        }

        [Fact]
        public void ClassifyAction_StrategyDeactivate_NoResourceImpact()
        {
            var a = new GameAction
            {
                Type = GameActionType.StrategyDeactivate,
                StrategyId = "S1",
                UT = 500.0
            };
            var exp = LedgerOrchestrator.ClassifyAction(a);
            Assert.Equal(KscActionExpectationClassifier.KscReconcileClass.NoResourceImpact, exp.Class);
        }

        [Fact]
        public void ReconcileKscAction_StrategyActivate_MatchingStrategySetupDebit_NoWarn()
        {
            // Happy path: the StrategyActivated patch fires after Strategy.Activate
            // deducted InitialCostFunds, so the FundsChanged(StrategySetup) event is
            // already in the store. Reconcile must match it cleanly.
            var events = new List<GameStateEvent>
            {
                new GameStateEvent
                {
                    ut = 1000.0,
                    eventType = GameStateEventType.FundsChanged,
                    key = "StrategySetup",
                    valueBefore = 50000.0,
                    valueAfter = 42500.0  // -7500
                }
            };
            var action = new GameAction
            {
                UT = 1000.0,
                Type = GameActionType.StrategyActivate,
                StrategyId = "UnpaidResearch",
                SetupCost = 7500f
            };
            var ledger = new List<GameAction> { action };

            LedgerOrchestrator.ReconcileKscAction(events, ledger, action, 1000.0);

            Assert.DoesNotContain(logLines, l => l.Contains("KSC reconciliation"));
        }

        // ================================================================
        // Emitter behavior (static helpers; Harmony patch tested in-game)
        // ================================================================

        [Fact]
        public void BuildStrategyActivateDetail_ConverterRoundTrip_PreservesNumericFields()
        {
            // Belt-and-braces: go from builder -> event -> converter and assert the
            // numeric fields survive the IC round-trip with full precision.
            string detail = GameStateRecorder.BuildStrategyActivateDetail(
                "T", "D", factor: 0.125f, setupFunds: 12345.5f,
                setupSci: 0f, setupRep: 0f,
                sourceResource: StrategyResource.Science,
                targetResource: StrategyResource.Reputation);
            var evt = new GameStateEvent
            {
                ut = 1.0,
                eventType = GameStateEventType.StrategyActivated,
                key = "S",
                detail = detail
            };
            var action = GameStateEventConverter.ConvertStrategyActivated(evt, null);

            Assert.Equal(StrategyResource.Science, action.SourceResource);
            Assert.Equal(StrategyResource.Reputation, action.TargetResource);
            Assert.Equal(0.125f, action.Commitment);
            Assert.Equal(12345.5f, action.SetupCost);
            Assert.Equal(0f, action.SetupScienceCost);
            Assert.Equal(0f, action.SetupReputationCost);
        }

        // ================================================================
        // End-to-end: walk a StrategyActivate action through the ledger
        // ================================================================

        [Fact]
        public void EndToEnd_ActivateDeactivateWalk_PopulatesActiveStrategies()
        {
            // Register Strategies at the module position the RecalculationEngine
            // expects and walk an activate + deactivate pair. The module must see
            // both actions and land in the expected activeStrategies state.
            var strategies = new StrategiesModule();
            modules.Register(
                strategies, RecalculationModuleSet.ModuleTier.Strategy);

            var activateEvt = new GameStateEvent
            {
                ut = 100.0,
                eventType = GameStateEventType.StrategyActivated,
                key = "UnpaidResearch",
                detail = GameStateRecorder.BuildStrategyActivateDetail(
                    "Unpaid Research Program", "Science",
                    factor: 0.1f, setupFunds: 5000f, setupSci: 0f, setupRep: 0f)
            };

            var activateAction = GameStateEventConverter.ConvertStrategyActivated(
                activateEvt, null);
            var actions = new List<GameAction> { activateAction };

            RecalculationEngine.Recalculate(modules, actions);
            Assert.True(strategies.IsStrategyActive("UnpaidResearch"));
            Assert.Equal(1, strategies.GetActiveStrategyCount());

            // Deactivate at UT=200.
            var deactivateEvt = new GameStateEvent
            {
                ut = 200.0,
                eventType = GameStateEventType.StrategyDeactivated,
                key = "UnpaidResearch",
                detail = GameStateRecorder.BuildStrategyDeactivateDetail(
                    "Unpaid Research Program", "Science",
                    factor: 0.1f, activeDurationSec: 100.0)
            };
            actions.Add(GameStateEventConverter.ConvertStrategyDeactivated(
                deactivateEvt, null));

            RecalculationEngine.Recalculate(modules, actions);
            Assert.False(strategies.IsStrategyActive("UnpaidResearch"));
            Assert.Equal(0, strategies.GetActiveStrategyCount());
        }

        [Fact]
        public void EndToEnd_OnKscSpending_StrategyActivated_WritesStrategyActivateAction()
        {
            // OnKscSpending routes the StrategyActivated event through ConvertEvent
            // into the ledger, assigning a sequence number and running reconciliation.
            LedgerOrchestrator.Initialize();

            var evt = new GameStateEvent
            {
                ut = 1234.0,
                eventType = GameStateEventType.StrategyActivated,
                key = "UnpaidResearch",
                detail = GameStateRecorder.BuildStrategyActivateDetail(
                    "Unpaid Research Program", "Science",
                    factor: 0.1f, setupFunds: 5000f, setupSci: 4f, setupRep: 3f)
            };
            GameStateStore.AddEvent(ref evt);

            float repBefore = 100f;
            var repResult = ReputationModule.ApplyReputationCurve(-3f, repBefore);

            var fundsEvt = new GameStateEvent
            {
                ut = 1234.0,
                eventType = GameStateEventType.FundsChanged,
                key = "StrategySetup",
                valueBefore = 50000.0,
                valueAfter = 45000.0
            };
            GameStateStore.AddEvent(ref fundsEvt);
            var scienceEvt = new GameStateEvent
            {
                ut = 1234.0,
                eventType = GameStateEventType.ScienceChanged,
                key = "StrategySetup",
                valueBefore = 20.0,
                valueAfter = 16.0
            };
            GameStateStore.AddEvent(ref scienceEvt);
            var repEvt = new GameStateEvent
            {
                ut = 1234.0,
                eventType = GameStateEventType.ReputationChanged,
                key = "StrategySetup",
                valueBefore = repBefore,
                valueAfter = repBefore + repResult.actualDelta
            };
            GameStateStore.AddEvent(ref repEvt);

            LedgerOrchestrator.OnKscSpending(evt);

            var written = Ledger.Actions.FirstOrDefault(a =>
                a.Type == GameActionType.StrategyActivate &&
                a.StrategyId == "UnpaidResearch");
            Assert.NotNull(written);
            Assert.Equal(5000f, written.SetupCost);
            Assert.Equal(4f, written.SetupScienceCost);
            Assert.Equal(3f, written.SetupReputationCost);
            Assert.DoesNotContain(logLines, l => l.Contains("KSC reconciliation (funds)"));
            Assert.DoesNotContain(logLines, l => l.Contains("KSC reconciliation (sci)"));
            Assert.DoesNotContain(logLines, l => l.Contains("KSC reconciliation (rep)"));

            // The INFO line from GameStateRecorder.OnContractCompleted's cousin is
            // the KSC spending line; pin it so the log-assertion requirement is met.
            Assert.Contains(logLines, l =>
                l.Contains("[LedgerOrchestrator]") &&
                l.Contains("KSC spending recorded") &&
                l.Contains("StrategyActivate"));
        }

        [Fact]
        public void RecalculateAndPatch_StrategyActivateSetupCostsAffectScienceAndRepBalances()
        {
            LedgerOrchestrator.Initialize();
            logLines.Clear();

            Ledger.AddAction(new GameAction
            {
                UT = 0.0,
                Type = GameActionType.ScienceInitial,
                InitialScience = 20f
            });
            Ledger.AddAction(new GameAction
            {
                UT = 0.0,
                Type = GameActionType.ReputationInitial,
                InitialReputation = 100f
            });

            var action = new GameAction
            {
                UT = 100.0,
                Type = GameActionType.StrategyActivate,
                StrategyId = "AggressiveNegotiations",
                SetupScienceCost = 4f,
                SetupReputationCost = 3f
            };
            Ledger.AddAction(action);

            var repResult = ReputationModule.ApplyReputationCurve(-3f, 100f);

            LedgerOrchestrator.RecalculateAndPatch();

            Assert.Equal(16.0, LedgerOrchestrator.Science.GetRunningScience(), 3);
            Assert.Equal(16.0, LedgerOrchestrator.Science.GetAvailableScience(), 3);
            Assert.Equal(4.0, LedgerOrchestrator.Science.GetTotalCommittedSpendings(), 3);
            Assert.Equal(repResult.actualDelta, action.EffectiveRep, 0.001f);
            Assert.Equal(repResult.newRep, LedgerOrchestrator.Reputation.GetRunningRep(), 0.001f);
            Assert.Contains(logLines, l =>
                l.Contains("[ScienceModule]") &&
                l.Contains("StrategyActivate science") &&
                l.Contains("AggressiveNegotiations"));
            Assert.Contains(logLines, l =>
                l.Contains("[Reputation]") &&
                l.Contains("StrategyActivate rep") &&
                l.Contains("AggressiveNegotiations"));
        }

        [Fact]
        public void EndToEnd_OnKscSpending_StrategyDeactivated_WritesNoResourceAction()
        {
            LedgerOrchestrator.Initialize();

            var evt = new GameStateEvent
            {
                ut = 2000.0,
                eventType = GameStateEventType.StrategyDeactivated,
                key = "UnpaidResearch",
                detail = GameStateRecorder.BuildStrategyDeactivateDetail(
                    "Unpaid Research Program", "Science",
                    factor: 0.1f, activeDurationSec: 1000.0)
            };

            LedgerOrchestrator.OnKscSpending(evt);

            var written = Ledger.Actions.FirstOrDefault(a =>
                a.Type == GameActionType.StrategyDeactivate &&
                a.StrategyId == "UnpaidResearch");
            Assert.NotNull(written);
            // The production channel tag. Until the 2026-09-16 audit this guarded the literal
            // "KSC reconciliation: Funds mismatch", which KscActionReconciler never emits -
            // it words its warnings "KSC reconciliation (funds): ..." - so the negative
            // assertion could not fail for any behavior.
            Assert.DoesNotContain(logLines, l => l.Contains("KSC reconciliation (funds)"));
        }

        // ================================================================
        // STRATEGY-SCIENCE-CONVERSION-LEAK: the science INPUT leg of a stock
        // CurrencyExchanger / CurrencyConverter exchange (Patents Licensing,
        // researchIPsellout). See docs/dev/todo-and-known-bugs.md.
        // ================================================================

        [Fact]
        public void EnumValue_StrategyScienceDebit_AppendedAt32()
        {
            // Append-only enum contract: existing ledgers with action ids 0-31 continue
            // to load, and any future addition must keep this id fixed.
            Assert.Equal(32, (int)GameActionType.StrategyScienceDebit);
        }

        [Fact]
        public void RoundTrip_StrategyScienceDebit_SurvivesSaveLoad()
        {
            logLines.Clear();

            var original = new GameAction
            {
                UT = 8599.8755059835421,
                Type = GameActionType.StrategyScienceDebit,
                RecordingId = "rec-round-trip",
                Cost = 108.84171851920314f
            };

            var parent = new ConfigNode("ROOT");
            original.SerializeInto(parent);
            var reloaded = GameAction.DeserializeFrom(parent.GetNode("GAME_ACTION"));

            Assert.Equal(original.Type, reloaded.Type);
            Assert.Equal(original.UT, reloaded.UT);
            Assert.Equal(original.RecordingId, reloaded.RecordingId);
            // "R" round-trips the float byte-exact.
            Assert.Equal(original.Cost, reloaded.Cost);
            // Deliberately carries no tech-node id.
            Assert.Null(reloaded.NodeId);
            Assert.Empty(logLines);
        }

        [Fact]
        public void ClassifyAction_StrategyScienceDebit_TransformedSkip()
        {
            var a = new GameAction
            {
                UT = 8599.8755059835421,
                Type = GameActionType.StrategyScienceDebit,
                Cost = 108.84171851920314f
            };

            var exp = LedgerOrchestrator.ClassifyAction(a);

            // Transformed/skip, NOT NoResourceImpact (it moves the science pool) and NOT
            // Untransformed (the row is BUILT from the very event a leg would pair
            // against, so a leg could never catch anything).
            Assert.Equal(KscActionExpectationClassifier.KscReconcileClass.Transformed, exp.Class);
            Assert.False(exp.ScienceLeg.IsPresent);
            Assert.Contains("strategy currency-exchange science leg", exp.SkipReason);
        }

        [Fact]
        public void ClassifyAction_StrategyScienceCredit_TransformedSkip()
        {
            // The MIRROR of the debit cell above: the query family's science OUTPUT leg.
            // Same reason, same verdict - the converter mutates a CurrencyModifierQuery in
            // place and the ScienceChanged that follows carries the ORIGINAL reason, so no
            // reason-keyed event exists to pair against and an Untransformed leg would
            // WARN on every converter row. Falling through to the generic earning default
            // would carry exactly that leg.
            var a = new GameAction
            {
                UT = 8599.8755059835421,
                Type = GameActionType.StrategyScienceCredit,
                ScienceAwarded = 5f
            };

            var exp = LedgerOrchestrator.ClassifyAction(a);

            Assert.Equal(KscActionExpectationClassifier.KscReconcileClass.Transformed, exp.Class);
            Assert.False(exp.ScienceLeg.IsPresent);
            Assert.Contains("strategy currency-converter science yield", exp.SkipReason);
        }

        [Fact]
        public void ClassifyAction_StrategyConverterFundsSpending_TransformedSkip()
        {
            // The QUERY family's funds debit. The default FundsSpending arm expects a
            // FundsChanged event keyed "RnDPartPurchase" of -FundsSpent, and this family
            // emits no reason-keyed event at all (the converter mutates the query in place
            // and the FundsChanged that follows carries the ORIGINAL reason and the NET
            // amount), so an Untransformed leg would WARN on every single row.
            var a = new GameAction
            {
                UT = 8599.8755059835421,
                Type = GameActionType.FundsSpending,
                FundsSpent = 5000f,
                FundsSpendingSource = FundsSpendingSource.StrategyConverter
            };

            var exp = LedgerOrchestrator.ClassifyAction(a);

            Assert.Equal(KscActionExpectationClassifier.KscReconcileClass.Transformed, exp.Class);
            Assert.False(exp.FundsLeg.IsPresent);
            Assert.Contains("strategy currency-converter funds debit", exp.SkipReason);
        }

        [Fact]
        public void ClassifyAction_OrdinaryPartPurchaseSpending_StillPairsAgainstItsEvent()
        {
            // The negative half of the cell above: adding the converter arm must not
            // divert the ordinary spending rows, which DO have a reason-keyed event.
            var a = new GameAction
            {
                UT = 8599.8755059835421,
                Type = GameActionType.FundsSpending,
                FundsSpent = 5000f,
                FundsSpendingSource = FundsSpendingSource.Other
            };

            var exp = LedgerOrchestrator.ClassifyAction(a);

            Assert.Equal(KscActionExpectationClassifier.KscReconcileClass.Untransformed, exp.Class);
            Assert.True(exp.FundsLeg.IsPresent);
            Assert.Equal("RnDPartPurchase", exp.FundsLeg.ExpectedReasonKey);
        }

        [Fact]
        public void EndToEnd_OnKscSpending_ScienceChangedStrategyInput_WritesStrategyScienceDebit()
        {
            LedgerOrchestrator.Initialize();

            var evt = new GameStateEvent
            {
                ut = 8599.8755059835421,
                eventType = GameStateEventType.ScienceChanged,
                key = GameStateEventConverter.StrategyInputReasonKey,
                valueBefore = 750.0,
                valueAfter = 641.15828148
            };
            GameStateStore.AddEvent(ref evt);

            LedgerOrchestrator.OnKscSpending(evt);

            var written = Ledger.Actions
                .Where(a => a.Type == GameActionType.StrategyScienceDebit)
                .ToList();
            Assert.Single(written);
            Assert.Equal(108.84171852, (double)written[0].Cost, 4);
            Assert.NotEqual(0, written[0].Sequence);

            // The tech-node domain stays clean: no ScienceSpending row was written.
            Assert.DoesNotContain(Ledger.Actions, a => a.Type == GameActionType.ScienceSpending);

            Assert.Contains(logLines, l =>
                l.Contains("[LedgerOrchestrator]") &&
                l.Contains("KSC spending recorded") &&
                l.Contains("StrategyScienceDebit"));
        }

        [Fact]
        public void RecalculateAndPatch_StrategyExchange_FundsCreditAndScienceDebitBothLand()
        {
            // THE regression cell for STRATEGY-SCIENCE-CONVERSION-LEAK. This is exactly
            // the shape the committed C2Career fixture is MISSING: at one KSC-frozen UT
            // the exchange's funds credit and its science debit both exist. Before the
            // fix only the credit was captured, so the reconstruction ran science high
            // by the traded-away amount (+108.84 on c2). See the
            // STRATEGY-SCIENCE-CONVERSION-LEAK entry in docs/dev/todo-and-known-bugs.md.
            //
            // It doubles as the ORDERING cell. RecalculationEngine.IsSpendingType has NO
            // StrategyScienceDebit arm (an arm there would be inert for ordering and
            // harmful for Reconcile pruning - see the comment at that switch and
            // LedgerTests.Reconcile_ColdLoadMaxUtZero_KeepsTaggedStrategyScienceDebit).
            // SortActions keys its secondary level on IsEarningType ONLY, so every
            // non-earning type already sorts after earnings at a shared UT. The seed is
            // deliberately SMALLER than the debit and a same-UT ScienceEarning covers the
            // difference, so the order is observable in the balance and in the log: the
            // earning first leaves the debit affordable, the debit first would dip
            // negative and print the "ahead of its earnings" line.
            LedgerOrchestrator.Initialize();
            logLines.Clear();

            const float SeedScience = 50f;
            const float EarnedScience = 200f;
            const float ExchangeScienceCost = 108.84171851920314f;

            Ledger.AddAction(new GameAction
            {
                UT = 0.0,
                Type = GameActionType.ScienceInitial,
                InitialScience = SeedScience
            });
            Ledger.AddAction(new GameAction
            {
                UT = 0.0,
                Type = GameActionType.FundsInitial,
                InitialFunds = 33000f
            });

            const double ExchangeUT = 8599.8755059835421;
            Ledger.AddAction(new GameAction
            {
                UT = ExchangeUT,
                Type = GameActionType.ScienceEarning,
                SubjectId = "subj-exchange",
                ScienceAwarded = EarnedScience,
                SubjectMaxValue = EarnedScience
            });
            Ledger.AddAction(new GameAction
            {
                UT = ExchangeUT,
                Type = GameActionType.FundsEarning,
                FundsAwarded = 4574.84863f,
                FundsSource = FundsEarningSource.Strategy
            });
            Ledger.AddAction(new GameAction
            {
                UT = ExchangeUT,
                Type = GameActionType.StrategyScienceDebit,
                Cost = ExchangeScienceCost
            });

            LedgerOrchestrator.RecalculateAndPatch();

            // EXACT equality, not a 2dp window: the walk is seed + earning - debit in
            // that order, over the same float-to-double conversions.
            Assert.Equal(
                (double)SeedScience + (double)EarnedScience - (double)ExchangeScienceCost,
                LedgerOrchestrator.Science.GetRunningScience());
            Assert.Equal(33000.0 + 4574.84863,
                LedgerOrchestrator.Funds.GetRunningBalance(), 2);

            // The ordering proof: the debit ran against a balance the earning had already
            // credited (50 + 200 = 250 covers 108.84). Had it run first it would have hit
            // 50 - 108.84 and logged the ahead-of-its-earnings line instead.
            Assert.Contains(logLines, l =>
                l.Contains("[ScienceModule]") &&
                l.Contains("StrategyScienceDebit: cost="));
            Assert.DoesNotContain(logLines, l =>
                l.Contains("StrategyScienceDebit ahead of its earnings"));
        }

        [Fact]
        public void DeduplicateAgainstLedger_TwoExchangesSameUtDifferentAmounts_BothSurvive()
        {
            // GetActionKey gives StrategyScienceDebit a RecordingId + Cost key precisely
            // so the KSC clock's FROZEN UT cannot collapse two distinct exchanges into
            // one. Distinct amounts survive.
            //
            // DOCUMENTED LIMITATION, not fixed here: two exchanges of the SAME amount at
            // the same UT still collapse (the amount is the only disambiguator available
            // at this seam - the ScienceChanged event's key is the transaction reason and
            // carries no strategy identity). Recorded as a residual on the
            // STRATEGY-SCIENCE-CONVERSION-LEAK entry rather than closed with an invented
            // ordinal. The direct KSC door does no dedup at all.
            LedgerOrchestrator.Initialize();

            const double ExchangeUT = 8599.8755059835421;
            Ledger.AddAction(new GameAction
            {
                UT = ExchangeUT,
                Type = GameActionType.StrategyScienceDebit,
                Cost = 108.84171851920314f
            });

            var candidates = new List<GameAction>
            {
                new GameAction
                {
                    UT = ExchangeUT,
                    Type = GameActionType.StrategyScienceDebit,
                    Cost = 108.84171851920314f   // identical -> a duplicate
                },
                new GameAction
                {
                    UT = ExchangeUT,
                    Type = GameActionType.StrategyScienceDebit,
                    Cost = 42.5f                 // different amount -> a distinct row
                }
            };

            var result = LedgerOrchestrator.DeduplicateAgainstLedger(candidates);

            Assert.Single(result);
            Assert.Equal(42.5f, result[0].Cost);
        }

        [Theory]
        // Ownerless KSC exchange: forwarded straight to the ledger.
        [InlineData("", false, true)]
        [InlineData(null, false, true)]
        // A live recorder owns the event: it flows through the commit-time
        // ConvertEvents path instead, so the direct forward must stand down.
        [InlineData("", true, false)]
        [InlineData("rec-1", true, false)]
        // Tagged with no live recorder is tag drift, not proof of ownerlessness.
        [InlineData("rec-1", false, false)]
        public void RecorderDoor_ScienceStrategyInput_ForwardsOnlyWhenOwnerless(
            string recordingTag, bool hasLiveRecorder, bool expected)
        {
            // The science leg reuses the exact same door predicate as the funds and
            // reputation legs; this pins that it keeps the same answers.
            Assert.Equal(expected,
                GameStateRecorder.ShouldForwardDirectLedgerEvent(recordingTag, hasLiveRecorder));
        }

        [Fact]
        public void Recorder_OnScienceChanged_ForwardsStrategyInputAfterTheEmit()
        {
            // OnScienceChanged is an instance handler that needs a live KSP runtime, so
            // the hookup is pinned by source scan (the pattern used for the recovery
            // subscription pair). Two things are load-bearing: the forward exists at
            // all, and it FOLLOWS the Emit - the recalc OnKscSpending runs at its tail
            // reads GameStateStore synchronously (the pending-strategy-debit helper must
            // see this event to net it against the row being written), so an earlier call
            // would compute against a store that has not seen it yet.
            string path = Path.GetFullPath(Path.Combine(
                AppDomain.CurrentDomain.BaseDirectory,
                "..", "..", "..", "..", "..", "Source", "Parsek", "GameActions", "GameStateRecorder.cs"));
            Assert.True(File.Exists(path), "source file not found for scan: " + path);
            string source = SourceScanText.StripCSharpComments(SourceTextCache.ReadAllText(path));

            int handlerStart = source.IndexOf("private void OnScienceChanged(", StringComparison.Ordinal);
            Assert.True(handlerStart >= 0, "OnScienceChanged not found");
            int handlerEnd = source.IndexOf("private void OnReputationChanged(", StringComparison.Ordinal);
            Assert.True(handlerEnd > handlerStart, "OnReputationChanged not found after OnScienceChanged");
            string body = source.Substring(handlerStart, handlerEnd - handlerStart);

            int emitIndex = body.IndexOf("Emit(ref sciEvt", StringComparison.Ordinal);
            int forwardIndex = body.IndexOf(
                "LedgerOrchestrator.OnKscSpending(sciEvt)", StringComparison.Ordinal);
            Assert.True(emitIndex >= 0, "OnScienceChanged no longer emits its ScienceChanged event");
            Assert.True(forwardIndex > emitIndex,
                "OnScienceChanged must forward StrategyInput to the ledger AFTER the Emit");

            // Anchor on the WHOLE if-statement, whitespace-collapsed. Asserting the two
            // conditions as separate substrings was negation-blind: inserting a '!' in
            // front of ShouldForwardDirectLedgerEvent - which inverts the door and
            // forwards exactly the events a live recorder already owns - left both
            // substring assertions green.
            string collapsed = Regex.Replace(body, @"\s+", " ");
            Assert.Contains(
                "if (reason == TransactionReasons.StrategyInput && " +
                "ShouldForwardDirectLedgerEvent(sciEvt.recordingId, HasClaimingLiveRecorder())) " +
                "LedgerOrchestrator.OnKscSpending(sciEvt);",
                collapsed);
        }
    }
}
