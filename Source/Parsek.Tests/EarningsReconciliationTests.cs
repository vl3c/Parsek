using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Threading;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Covers §I/#394 of career-earnings-bundle plan: a commit-time reconciliation
    /// diagnostic compares the sum of dropped FundsChanged/ReputationChanged/
    /// ScienceChanged events (which the converter intentionally drops to avoid
    /// double-counting against recovery/contract/milestone channels) against the
    /// sum of effective emitted earning/spending actions in the same UT window.
    ///
    /// The drop itself must remain — re-emitting FundsChanged as FundsEarning would
    /// double-count against recovery. The diagnostic is log-only and fires WARN
    /// when the two sides disagree beyond tolerance.
    /// </summary>
    [Collection("Sequential")]
    public class EarningsReconciliationTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();

        public EarningsReconciliationTests()
        {
            GameStateStore.ResetForTesting();
            MilestoneStore.ResetForTesting();
            RecordingStore.ResetForTesting();
            LedgerOrchestrator.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = false;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);

            GameStateStore.SuppressLogging = true;
            PostWalkActionReconciler.SetResourceTrackingAvailabilityForTesting(true, true, true);
        }

        public void Dispose()
        {
            PostWalkActionReconciler.SetResourceTrackingAvailabilityForTesting(null, null, null);
            LedgerOrchestrator.ResetForTesting();
            RecordingStore.ResetForTesting();
            MilestoneStore.ResetForTesting();
            GameStateStore.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        private static GameStateEvent MakeFundsChanged(double ut, double before, double after)
        {
            return new GameStateEvent
            {
                ut = ut,
                eventType = GameStateEventType.FundsChanged,
                valueBefore = before,
                valueAfter = after
            };
        }

        [Fact]
        public void Reconcile_PerfectMatch_NoWarn()
        {
            // A recovery of +2000 captured as both a FundsChanged and a FundsEarning(Recovery).
            var events = new List<GameStateEvent>
            {
                MakeFundsChanged(150, 5000, 7000)  // +2000
            };
            var newActions = new List<GameAction>
            {
                new GameAction
                {
                    UT = 150,
                    Type = GameActionType.FundsEarning,
                    FundsSource = FundsEarningSource.Recovery,
                    FundsAwarded = 2000f
                }
            };

            LedgerOrchestrator.ReconcileEarningsWindow(events, newActions,
                startUT: 100, endUT: 200);

            Assert.DoesNotContain(logLines, l => l.Contains("Earnings reconciliation"));
        }

        [Fact]
        public void Reconcile_MissingFundsEarning_LogsWarn()
        {
            // Store observed +8000 funds but no emitted action (the shape of c1's bug).
            var events = new List<GameStateEvent>
            {
                MakeFundsChanged(150, 0, 8000)
            };
            var newActions = new List<GameAction>();  // nothing emitted

            LedgerOrchestrator.ReconcileEarningsWindow(events, newActions,
                startUT: 100, endUT: 200);

            Assert.Contains(logLines, l =>
                l.Contains("[LedgerOrchestrator]") &&
                l.Contains("Earnings reconciliation (funds)") &&
                l.Contains("8000") && l.Contains("0"));
        }

        [Fact]
        public void Reconcile_ReputationMismatch_LogsWarn()
        {
            var events = new List<GameStateEvent>
            {
                new GameStateEvent
                {
                    ut = 150,
                    eventType = GameStateEventType.ReputationChanged,
                    valueBefore = 10, valueAfter = 35
                }
            };
            var newActions = new List<GameAction>();

            LedgerOrchestrator.ReconcileEarningsWindow(events, newActions,
                startUT: 100, endUT: 200);

            Assert.Contains(logLines, l =>
                l.Contains("[LedgerOrchestrator]") &&
                l.Contains("Earnings reconciliation (rep)") &&
                l.Contains("25"));  // 35 - 10 = 25
        }

        [Fact]
        public void Reconcile_ScienceMismatch_LogsWarn()
        {
            var events = new List<GameStateEvent>
            {
                new GameStateEvent
                {
                    ut = 150,
                    eventType = GameStateEventType.ScienceChanged,
                    valueBefore = 0, valueAfter = 16.44
                }
            };
            var newActions = new List<GameAction>();

            LedgerOrchestrator.ReconcileEarningsWindow(events, newActions,
                startUT: 100, endUT: 200);

            Assert.Contains(logLines, l =>
                l.Contains("[LedgerOrchestrator]") &&
                l.Contains("Earnings reconciliation (sci)"));
        }

        [Fact]
        public void Reconcile_StrategyExchangeInsideCommitWindow_NoMissingChannelWarn()
        {
            // STRATEGY-SCIENCE-CONVERSION-LEAK. ComputeEarningsWindowStoreDeltas sums
            // every in-window ScienceChanged delta that passes its recording-scope filter
            // regardless of the reason key, so an exchange landing inside a flight commit
            // window shows up on the STORE side. Without the matching emitted-side arm
            // (ComputeEarningsWindowEmittedDeltas' StrategyScienceDebit case) it looks
            // like a missing earning channel and WARNs on a perfectly captured exchange.
            //
            // Mutation check: deleting that case reds this cell.
            var events = new List<GameStateEvent>
            {
                new GameStateEvent
                {
                    ut = 150,
                    eventType = GameStateEventType.ScienceChanged,
                    key = GameStateEventConverter.StrategyInputReasonKey,
                    valueBefore = 750.0,
                    valueAfter = 641.15828148
                }
            };
            var newActions = new List<GameAction>
            {
                new GameAction
                {
                    UT = 150,
                    Type = GameActionType.StrategyScienceDebit,
                    Cost = 108.84171851920314f
                }
            };

            LedgerOrchestrator.ReconcileEarningsWindow(events, newActions,
                startUT: 100, endUT: 200);

            Assert.DoesNotContain(logLines, l => l.Contains("Earnings reconciliation (sci)"));
        }

        [Fact]
        public void Reconcile_AllTrackersUnavailable_SkipsWarns_AndLogsOnce()
        {
            PostWalkActionReconciler.SetResourceTrackingAvailabilityForTesting(false, false, false);

            var events = new List<GameStateEvent>
            {
                MakeFundsChanged(150, 0, 8000)
            };
            var newActions = new List<GameAction>();

            LedgerOrchestrator.ReconcileEarningsWindow(events, newActions,
                startUT: 100, endUT: 200);
            LedgerOrchestrator.ReconcileEarningsWindow(events, newActions,
                startUT: 100, endUT: 200);

            int skipLogs = 0;
            foreach (var line in logLines)
            {
                if (line.Contains("Earnings reconcile skipped: sandbox / tracker unavailable"))
                    skipLogs++;
            }

            Assert.DoesNotContain(logLines, l => l.Contains("Earnings reconciliation ("));
            Assert.Equal(1, skipLogs);
        }

        [Fact]
        public void Reconcile_FundsTrackerUnavailable_OnlyTrackedLegsWarn()
        {
            PostWalkActionReconciler.SetResourceTrackingAvailabilityForTesting(false, true, true);

            var events = new List<GameStateEvent>
            {
                MakeFundsChanged(150, 0, 8000),
                new GameStateEvent
                {
                    ut = 150,
                    eventType = GameStateEventType.ReputationChanged,
                    valueBefore = 10,
                    valueAfter = 35
                },
                new GameStateEvent
                {
                    ut = 150,
                    eventType = GameStateEventType.ScienceChanged,
                    valueBefore = 0,
                    valueAfter = 5
                }
            };
            var newActions = new List<GameAction>();

            LedgerOrchestrator.ReconcileEarningsWindow(events, newActions,
                startUT: 100, endUT: 200);

            Assert.DoesNotContain(logLines, l => l.Contains("Earnings reconciliation (funds)"));
            Assert.Contains(logLines, l => l.Contains("Earnings reconciliation (rep)"));
            Assert.Contains(logLines, l => l.Contains("Earnings reconciliation (sci)"));
        }

        [Fact]
        public void Reconcile_OutsideWindow_Ignored()
        {
            // Events outside the UT window should not contribute.
            var events = new List<GameStateEvent>
            {
                MakeFundsChanged(50, 0, 5000),   // before window
                MakeFundsChanged(250, 0, 5000)   // after window
            };
            var newActions = new List<GameAction>();

            LedgerOrchestrator.ReconcileEarningsWindow(events, newActions,
                startUT: 100, endUT: 200);

            // Neither event counts — no warn.
            Assert.DoesNotContain(logLines, l => l.Contains("Earnings reconciliation"));
        }

        [Fact]
        public void Reconcile_ContractCompleteMatchesStore_Silent()
        {
            // Contract reward of 5000 funds + 10 rep should match a dropped FundsChanged
            // (+5000) and dropped ReputationChanged (+10).
            var events = new List<GameStateEvent>
            {
                MakeFundsChanged(150, 0, 5000),
                new GameStateEvent
                {
                    ut = 150,
                    eventType = GameStateEventType.ReputationChanged,
                    valueBefore = 0, valueAfter = 10
                }
            };
            var newActions = new List<GameAction>
            {
                new GameAction
                {
                    UT = 150,
                    Type = GameActionType.ContractComplete,
                    FundsReward = 5000f,
                    RepReward = 10f,
                    ContractId = "c1",
                    // #440B: ReconcileEarningsWindow now reads post-walk derived fields.
                    // Under identity transforms these match the raw values; seed them
                    // explicitly since this test bypasses RecalculateAndPatch.
                    Effective = true,
                    TransformedFundsReward = 5000f,
                    EffectiveRep = 10f,
                    TransformedScienceReward = 0f
                }
            };

            LedgerOrchestrator.ReconcileEarningsWindow(events, newActions,
                startUT: 100, endUT: 200);

            Assert.DoesNotContain(logLines, l => l.Contains("Earnings reconciliation"));
        }

        [Fact]
        public void Reconcile_MilestoneAchievementMatchesStore_Silent()
        {
            // Milestone awarding 3000 funds + 5 rep should match dropped channels.
            var events = new List<GameStateEvent>
            {
                MakeFundsChanged(150, 0, 3000),
                new GameStateEvent
                {
                    ut = 150,
                    eventType = GameStateEventType.ReputationChanged,
                    valueBefore = 0, valueAfter = 5
                }
            };
            var newActions = new List<GameAction>
            {
                new GameAction
                {
                    UT = 150,
                    Type = GameActionType.MilestoneAchievement,
                    MilestoneFundsAwarded = 3000f,
                    MilestoneRepAwarded = 5f,
                    MilestoneId = "Mun/Landing",
                    // #440B: rep leg now reads EffectiveRep; seed to curve-identity value.
                    Effective = true,
                    EffectiveRep = 5f
                }
            };

            LedgerOrchestrator.ReconcileEarningsWindow(events, newActions,
                startUT: 100, endUT: 200);

            Assert.DoesNotContain(logLines, l => l.Contains("Earnings reconciliation"));
        }

        [Fact]
        public void Reconcile_FundsSpendingMatchesDroppedNegative_Silent()
        {
            // A part purchase of 600 should show as a dropped FundsChanged (-600)
            // AND a FundsSpending(600).
            var events = new List<GameStateEvent>
            {
                MakeFundsChanged(150, 10000, 9400)
            };
            var newActions = new List<GameAction>
            {
                new GameAction
                {
                    UT = 150,
                    Type = GameActionType.FundsSpending,
                    FundsSpendingSource = FundsSpendingSource.Other,
                    FundsSpent = 600f
                }
            };

            LedgerOrchestrator.ReconcileEarningsWindow(events, newActions,
                startUT: 100, endUT: 200);

            Assert.DoesNotContain(logLines, l => l.Contains("Earnings reconciliation"));
        }

        // ================================================================
        // Phase B — KSC-side per-action reconciliation
        // (LedgerOrchestrator.ReconcileKscAction, wired from OnKscSpending)
        //
        // Matcher scope: UNTRANSFORMED action types only — part purchase, tech unlock,
        // facility upgrade/repair, kerbal hire, contract advance. Events are paired by
        // type + KSP TransactionReasons key (written as GameStateEvent.key by the
        // OnFundsChanged/OnScienceChanged/OnReputationChanged handlers) within the
        // 0.5 s epsilon.
        //
        // Transformed types (contract rewards, milestones, reputation earnings) skip
        // with a VERBOSE line until a post-walk reconciliation hook lands (Phase D).
        // ================================================================

        /// <summary>Helper for the new signature.</summary>
        private static void ReconcileKsc(
            List<GameStateEvent> events, List<GameAction> ledger, GameAction action, double ut)
        {
            LedgerOrchestrator.ReconcileKscAction(events, ledger, action, ut);
        }

        private static void EnsureVisibleRecording(string recordingId)
        {
            if (string.IsNullOrEmpty(recordingId) ||
                RecordingStore.IsCurrentTimelineRecordingId(recordingId))
            {
                return;
            }

            RecordingStore.AddRecordingWithTreeForTesting(new Recording
            {
                RecordingId = recordingId,
                VesselName = recordingId
            });
        }

        private static GameStateEvent MakeKeyedFundsChanged(
            double ut, double before, double after, string reason, string recordingId = "",
            bool visible = true)
        {
            if (visible)
                EnsureVisibleRecording(recordingId);

            return new GameStateEvent
            {
                ut = ut,
                eventType = GameStateEventType.FundsChanged,
                key = reason,
                valueBefore = before,
                valueAfter = after,
                recordingId = recordingId
            };
        }

        private static GameStateEvent MakeKeyedScienceChanged(
            double ut, double before, double after, string reason, string recordingId = "",
            bool visible = true)
        {
            if (visible)
                EnsureVisibleRecording(recordingId);

            return new GameStateEvent
            {
                ut = ut,
                eventType = GameStateEventType.ScienceChanged,
                key = reason,
                valueBefore = before,
                valueAfter = after,
                recordingId = recordingId
            };
        }

        private static GameStateEvent MakeKeyedRepChanged(
            double ut, double before, double after, string reason, string recordingId = "",
            bool visible = true)
        {
            if (visible)
                EnsureVisibleRecording(recordingId);

            return new GameStateEvent
            {
                ut = ut,
                eventType = GameStateEventType.ReputationChanged,
                key = reason,
                valueBefore = before,
                valueAfter = after,
                recordingId = recordingId
            };
        }

        private static object CreateKscExpectationLeg(
            GameStateEventType eventType,
            string expectedReasonKey,
            double expectedDelta,
            string modeName)
        {
            Type legType = typeof(KscActionExpectationClassifier).GetNestedType(
                "KscExpectationLeg",
                BindingFlags.NonPublic);
            Type modeType = typeof(KscActionExpectationClassifier).GetNestedType(
                "KscExpectationLegMode",
                BindingFlags.NonPublic);

            object leg = Activator.CreateInstance(legType);
            legType.GetField("IsPresent").SetValue(leg, true);
            legType.GetField("EventType").SetValue(leg, eventType);
            legType.GetField("ExpectedReasonKey").SetValue(leg, expectedReasonKey);
            legType.GetField("ExpectedDelta").SetValue(leg, expectedDelta);
            legType.GetField("Mode").SetValue(leg, Enum.Parse(modeType, modeName));
            return leg;
        }

        private static object CreateKscExpectedLegMatch(GameAction action, object leg)
        {
            Type matchType = typeof(KscActionReconciler).GetNestedType(
                "KscExpectedLegMatch",
                BindingFlags.NonPublic);
            object match = Activator.CreateInstance(matchType);
            matchType.GetField("Action").SetValue(match, action);
            matchType.GetField("Leg").SetValue(match, leg);
            return match;
        }

        // ---------- Key-match positive (no WARN on correct pair) ----------

        [Fact]
        public void ReconcileKsc_PartPurchase_KeyedRnDPartPurchase_NoWarn()
        {
            // KSC part purchase of 600 funds; the paired FundsChanged event is keyed
            // 'RnDPartPurchase' (TransactionReasons.RnDPartPurchase.ToString()).
            var events = new List<GameStateEvent>
            {
                MakeKeyedFundsChanged(1000, 50000, 49400, "RnDPartPurchase")  // -600
            };
            var action = new GameAction
            {
                UT = 1000,
                Type = GameActionType.FundsSpending,
                FundsSpendingSource = FundsSpendingSource.Other,
                FundsSpent = 600f,
                DedupKey = "solidBooster.v2"
            };
            var ledger = new List<GameAction> { action };

            ReconcileKsc(events, ledger, action, 1000);

            Assert.DoesNotContain(logLines, l => l.Contains("KSC reconciliation"));
        }

        [Fact]
        public void ReconcileKsc_FacilityUpgrade_KeyedStructureConstruction_NoWarn()
        {
            var events = new List<GameStateEvent>
            {
                MakeKeyedFundsChanged(2000, 200000, 125000, "StructureConstruction")  // -75000
            };
            var action = new GameAction
            {
                UT = 2000,
                Type = GameActionType.FacilityUpgrade,
                FacilityId = "VehicleAssemblyBuilding",
                ToLevel = 2,
                FacilityCost = 75000f
            };
            var ledger = new List<GameAction> { action };

            ReconcileKsc(events, ledger, action, 2000);

            Assert.DoesNotContain(logLines, l => l.Contains("KSC reconciliation"));
        }

        [Fact]
        public void ReconcileKsc_FacilityRepair_KeyedStructureRepair_NoWarn()
        {
            var events = new List<GameStateEvent>
            {
                MakeKeyedFundsChanged(2050, 100000, 75000, "StructureRepair")  // -25000
            };
            var action = new GameAction
            {
                UT = 2050,
                Type = GameActionType.FacilityRepair,
                FacilityId = "LaunchPad",
                FacilityCost = 25000f
            };
            var ledger = new List<GameAction> { action };

            ReconcileKsc(events, ledger, action, 2050);

            Assert.DoesNotContain(logLines, l => l.Contains("KSC reconciliation"));
        }

        [Fact]
        public void ReconcileKsc_TechUnlock_KeyedRnDTechResearch_NoWarn()
        {
            var events = new List<GameStateEvent>
            {
                MakeKeyedScienceChanged(3000, 120, 75, "RnDTechResearch")  // -45
            };
            var action = new GameAction
            {
                UT = 3000,
                Type = GameActionType.ScienceSpending,
                NodeId = "basicRocketry",
                Cost = 45f
            };
            var ledger = new List<GameAction> { action };

            ReconcileKsc(events, ledger, action, 3000);

            Assert.DoesNotContain(logLines, l => l.Contains("KSC reconciliation"));
        }

        [Fact]
        public void ReconcileKsc_KerbalHire_KeyedCrewRecruited_NoWarn()
        {
            var events = new List<GameStateEvent>
            {
                MakeKeyedFundsChanged(400, 50000, -12113, "CrewRecruited")  // -62113
            };
            var action = new GameAction
            {
                UT = 400,
                Type = GameActionType.KerbalHire,
                KerbalName = "Jeb",
                HireCost = 62113f
            };
            var ledger = new List<GameAction> { action };

            ReconcileKsc(events, ledger, action, 400);

            Assert.DoesNotContain(logLines, l => l.Contains("KSC reconciliation"));
        }

        [Fact]
        public void ReconcileKsc_ContractAdvance_KeyedContractAdvance_NoWarn()
        {
            var events = new List<GameStateEvent>
            {
                MakeKeyedFundsChanged(412.9, 22000, 24000, "ContractAdvance")  // +2000
            };
            var action = new GameAction
            {
                UT = 412.9,
                Type = GameActionType.ContractAccept,
                ContractId = "some-guid",
                AdvanceFunds = 2000f
            };
            var ledger = new List<GameAction> { action };

            ReconcileKsc(events, ledger, action, 412.9);

            Assert.DoesNotContain(logLines, l => l.Contains("KSC reconciliation"));
        }

        [Fact]
        public void ReconcileKsc_StrategyActivate_AllThreeResourceEventsPresent_NoWarn()
        {
            float repBefore = 500f;
            var repResult = ReputationModule.ApplyReputationCurve(-10f, repBefore);
            var events = new List<GameStateEvent>
            {
                MakeKeyedFundsChanged(1500, 100000, 90000, "StrategySetup"),
                MakeKeyedScienceChanged(1500, 40, 35, "StrategySetup"),
                MakeKeyedRepChanged(1500, repBefore, repBefore + repResult.actualDelta, "StrategySetup")
            };
            var action = new GameAction
            {
                UT = 1500,
                Type = GameActionType.StrategyActivate,
                SetupCost = 10000f,
                SetupScienceCost = 5f,
                SetupReputationCost = 10f
            };
            var ledger = new List<GameAction> { action };

            ReconcileKsc(events, ledger, action, 1500);

            Assert.DoesNotContain(logLines, l => l.Contains("KSC reconciliation"));
        }

        [Fact]
        public void ReconcileKsc_StrategyActivate_MissingRepEvent_OnlyRepWarn()
        {
            var events = new List<GameStateEvent>
            {
                MakeKeyedFundsChanged(1500, 100000, 90000, "StrategySetup"),
                MakeKeyedScienceChanged(1500, 40, 35, "StrategySetup")
            };
            var action = new GameAction
            {
                UT = 1500,
                Type = GameActionType.StrategyActivate,
                SetupCost = 10000f,
                SetupScienceCost = 5f,
                SetupReputationCost = 10f
            };
            var ledger = new List<GameAction> { action };

            ReconcileKsc(events, ledger, action, 1500);

            Assert.Contains(logLines, l =>
                l.Contains("KSC reconciliation (rep)") &&
                l.Contains("StrategyActivate") &&
                l.Contains("StrategySetup") &&
                l.Contains("no matching"));
            Assert.DoesNotContain(logLines, l => l.Contains("KSC reconciliation (funds)"));
            Assert.DoesNotContain(logLines, l => l.Contains("KSC reconciliation (sci)"));
        }

        [Fact]
        public void ReconcileKsc_StrategyActivate_MissingSciEvent_OnlySciWarn()
        {
            float repBefore = 500f;
            var repResult = ReputationModule.ApplyReputationCurve(-10f, repBefore);
            var events = new List<GameStateEvent>
            {
                MakeKeyedFundsChanged(1500, 100000, 90000, "StrategySetup"),
                MakeKeyedRepChanged(1500, repBefore, repBefore + repResult.actualDelta, "StrategySetup")
            };
            var action = new GameAction
            {
                UT = 1500,
                Type = GameActionType.StrategyActivate,
                SetupCost = 10000f,
                SetupScienceCost = 5f,
                SetupReputationCost = 10f
            };
            var ledger = new List<GameAction> { action };

            ReconcileKsc(events, ledger, action, 1500);

            Assert.Contains(logLines, l =>
                l.Contains("KSC reconciliation (sci)") &&
                l.Contains("StrategyActivate") &&
                l.Contains("StrategySetup") &&
                l.Contains("no matching"));
            Assert.DoesNotContain(logLines, l => l.Contains("KSC reconciliation (funds)"));
            Assert.DoesNotContain(logLines, l => l.Contains("KSC reconciliation (rep)"));
        }

        [Fact]
        public void ReconcileKsc_StrategyActivate_CoalescedRepEvent_ReplaysCurveAcrossAllMatchingLegs()
        {
            float repBefore = 500f;
            var firstAction = new GameAction
            {
                UT = 1500.0,
                Sequence = 1,
                Type = GameActionType.StrategyActivate,
                SetupReputationCost = 10f
            };
            var secondAction = new GameAction
            {
                UT = 1500.0,
                Sequence = 2,
                Type = GameActionType.StrategyActivate,
                SetupReputationCost = 20f
            };
            var firstResult = ReputationModule.ApplyReputationCurve(-firstAction.SetupReputationCost, repBefore);
            var secondResult = ReputationModule.ApplyReputationCurve(-secondAction.SetupReputationCost, firstResult.newRep);
            var events = new List<GameStateEvent>
            {
                MakeKeyedRepChanged(1500.0, repBefore, secondResult.newRep, "StrategySetup")
            };
            var ledger = new List<GameAction> { secondAction, firstAction };

            ReconcileKsc(events, ledger, firstAction, firstAction.UT);
            ReconcileKsc(events, ledger, secondAction, secondAction.UT);

            Assert.DoesNotContain(logLines, l => l.Contains("KSC reconciliation"));
        }

        [Fact]
        public void ComputeExpectedDeltaForLeg_ReputationCurve_SameUtMatchesUseSequenceTiebreaker()
        {
            Type matchType = typeof(KscActionReconciler).GetNestedType(
                "KscExpectedLegMatch",
                BindingFlags.NonPublic);
            Type matchListType = typeof(List<>).MakeGenericType(matchType);
            MethodInfo computeMethod = typeof(KscActionReconciler).GetMethod(
                "ComputeExpectedDeltaForLeg",
                BindingFlags.Static | BindingFlags.NonPublic);

            var firstAction = new GameAction { UT = 1500.0, Sequence = 1 };
            var secondAction = new GameAction { UT = 1500.0, Sequence = 2 };
            object firstLeg = CreateKscExpectationLeg(
                GameStateEventType.ReputationChanged,
                "StrategySetup",
                15.5,
                "ReputationCurve");
            object secondLeg = CreateKscExpectationLeg(
                GameStateEventType.ReputationChanged,
                "StrategySetup",
                -5.25,
                "ReputationCurve");
            var matches = (IList)Activator.CreateInstance(matchListType);
            matches.Add(CreateKscExpectedLegMatch(secondAction, secondLeg));
            matches.Add(CreateKscExpectedLegMatch(firstAction, firstLeg));

            double startingRep = 100.0;
            double actual = (double)computeMethod.Invoke(
                null,
                new object[] { firstLeg, matches, startingRep, 0.001 });

            var forwardFirst = ReputationModule.ApplyReputationCurve(15.5f, (float)startingRep);
            var forwardSecond = ReputationModule.ApplyReputationCurve(-5.25f, forwardFirst.newRep);
            double forwardExpected = forwardFirst.actualDelta + forwardSecond.actualDelta;
            var reverseFirst = ReputationModule.ApplyReputationCurve(-5.25f, (float)startingRep);
            var reverseSecond = ReputationModule.ApplyReputationCurve(15.5f, reverseFirst.newRep);
            double reverseExpected = reverseFirst.actualDelta + reverseSecond.actualDelta;

            var sortedFirst = (GameAction)matchType.GetField("Action").GetValue(matches[0]);
            var sortedSecond = (GameAction)matchType.GetField("Action").GetValue(matches[1]);

            // THRESHOLD LOWERED 0.1 -> 0.001 ON 2026-08-20, and the reason is the fix
            // rather than a weakened cell. This guard exists to prove the order of the
            // two legs is OBSERVABLE - that `Assert.Equal(forwardExpected, actual, 3)`
            // below is a real discriminator and not comparing a number against itself.
            // Restoring the granular loop's residual step
            // (CAREER-MILESTONE-REP-AWARD-RECONSTRUCTS-LOW) makes every award land much
            // closer to its nominal value, which SHRINKS the order dependence between
            // +15.5-then--5.25 and the reverse: it measures 0.00299, where it used to be
            // ~0.5. That is still six times the 0.0005 rounding tolerance of the
            // three-decimal comparison below, so the discriminator holds - with a stated
            // margin instead of an accidental one.
            Assert.True(Math.Abs(forwardExpected - reverseExpected) > 0.001,
                $"the two orderings must stay distinguishable at the precision this cell " +
                $"compares at; measured {Math.Abs(forwardExpected - reverseExpected):R}");
            Assert.Equal(1, sortedFirst.Sequence);
            Assert.Equal(2, sortedSecond.Sequence);
            Assert.Equal(forwardExpected, actual, 3);
            Assert.Empty(logLines);
        }

        // ---------- Key-match negative (type-correct, key-mismatch → WARN) ----------

        [Fact]
        public void ReconcileKsc_PartPurchase_EventKeyedDifferently_LogsWarn()
        {
            // Event exists but is keyed for a different reason (e.g. StructureConstruction
            // firing at almost the same UT as a PartPurchased callback). The matcher
            // must NOT latch onto the mismatched event. With no matching event, the
            // action's -600 produces a "missing event" WARN.
            var events = new List<GameStateEvent>
            {
                MakeKeyedFundsChanged(1000, 50000, 49400, "StructureConstruction")
            };
            var action = new GameAction
            {
                UT = 1000,
                Type = GameActionType.FundsSpending,
                FundsSpendingSource = FundsSpendingSource.Other,
                FundsSpent = 600f,
                DedupKey = "solidBooster.v2"
            };
            var ledger = new List<GameAction> { action };

            ReconcileKsc(events, ledger, action, 1000);

            Assert.Contains(logLines, l =>
                l.Contains("[LedgerOrchestrator]") &&
                l.Contains("KSC reconciliation (funds)") &&
                l.Contains("FundsSpending") &&
                l.Contains("RnDPartPurchase") &&
                l.Contains("no matching"));
        }

        [Fact]
        public void ReconcileKsc_TechUnlock_DeltaMismatch_LogsWarn()
        {
            // Event is correctly keyed but delta disagrees by 10 sci.
            var events = new List<GameStateEvent>
            {
                MakeKeyedScienceChanged(3000, 120, 65, "RnDTechResearch")  // -55
            };
            var action = new GameAction
            {
                UT = 3000,
                Type = GameActionType.ScienceSpending,
                NodeId = "basicRocketry",
                Cost = 45f  // action expects -45
            };
            var ledger = new List<GameAction> { action };

            ReconcileKsc(events, ledger, action, 3000);

            Assert.Contains(logLines, l =>
                l.Contains("[LedgerOrchestrator]") &&
                l.Contains("KSC reconciliation (sci)") &&
                l.Contains("ScienceSpending") &&
                l.Contains("delta mismatch"));
        }

        // ---------- Transformed-type skip (VERBOSE, no WARN) ----------

        [Fact]
        public void ReconcileKsc_ContractComplete_SkipsWithVerbose()
        {
            // A matching FundsChanged event exists and delta disagrees — but
            // ContractComplete is in the transformed set (strategy transform + rep curve),
            // so the matcher must not WARN.
            var events = new List<GameStateEvent>
            {
                MakeKeyedFundsChanged(500, 20000, 24700, "ContractReward"),
                new GameStateEvent { ut = 500, eventType = GameStateEventType.ReputationChanged, key = "ContractReward", valueBefore = 5, valueAfter = 12 }
            };
            var action = new GameAction
            {
                UT = 500,
                Type = GameActionType.ContractComplete,
                ContractId = "c1",
                FundsReward = 5000f,   // doesn't match observed 4700 (strategy diverted)
                RepReward = 10f         // doesn't match observed +7 (curve)
            };
            var ledger = new List<GameAction> { action };

            ReconcileKsc(events, ledger, action, 500);

            Assert.DoesNotContain(logLines, l =>
                l.Contains("KSC reconciliation") && l.Contains("WARN"));
            // Not strictly required that VERBOSE fires (rate-limited), but the skip path
            // must not produce a WARN regardless of how far the raw fields diverge.
            Assert.DoesNotContain(logLines, l => l.Contains("KSC reconciliation (funds)"));
            Assert.DoesNotContain(logLines, l => l.Contains("KSC reconciliation (rep)"));
        }

        [Fact]
        public void ReconcileKsc_MilestoneAchievement_SkipsWithVerbose()
        {
            var events = new List<GameStateEvent>
            {
                MakeKeyedFundsChanged(600, 20000, 22000, "Progression"),
                new GameStateEvent { ut = 600, eventType = GameStateEventType.ReputationChanged, key = "Progression", valueBefore = 0, valueAfter = 3 }
            };
            var action = new GameAction
            {
                UT = 600,
                Type = GameActionType.MilestoneAchievement,
                MilestoneId = "FirstLaunch",
                MilestoneFundsAwarded = 800f,  // doesn't match observed +2000
                MilestoneRepAwarded = 5f        // doesn't match observed +3
            };
            var ledger = new List<GameAction> { action };

            ReconcileKsc(events, ledger, action, 600);

            Assert.DoesNotContain(logLines, l => l.Contains("KSC reconciliation (funds)"));
            Assert.DoesNotContain(logLines, l => l.Contains("KSC reconciliation (rep)"));
        }

        [Fact]
        public void ReconcileKsc_ReputationEarning_SkipsWithVerbose()
        {
            var events = new List<GameStateEvent>
            {
                new GameStateEvent { ut = 700, eventType = GameStateEventType.ReputationChanged, key = "Progression", valueBefore = 10, valueAfter = 17 }
            };
            var action = new GameAction
            {
                UT = 700,
                Type = GameActionType.ReputationEarning,
                NominalRep = 10f    // curve squeezed to +7
            };
            var ledger = new List<GameAction> { action };

            ReconcileKsc(events, ledger, action, 700);

            Assert.DoesNotContain(logLines, l => l.Contains("KSC reconciliation (rep)"));
        }

        [Fact]
        public void ReconcileKsc_ContractCancel_SkipsWithVerbose()
        {
            // FundsPenalty is raw but RepPenalty is curve-affected — skip until post-walk hook.
            var events = new List<GameStateEvent>
            {
                MakeKeyedFundsChanged(800, 20000, 19000, "ContractPenalty"),
                new GameStateEvent { ut = 800, eventType = GameStateEventType.ReputationChanged, key = "ContractPenalty", valueBefore = 10, valueAfter = 7 }
            };
            var action = new GameAction
            {
                UT = 800,
                Type = GameActionType.ContractCancel,
                ContractId = "c2",
                FundsPenalty = 1000f,
                RepPenalty = 5f       // curve-compressed to -3
            };
            var ledger = new List<GameAction> { action };

            ReconcileKsc(events, ledger, action, 800);

            Assert.DoesNotContain(logLines, l => l.Contains("KSC reconciliation (funds)"));
            Assert.DoesNotContain(logLines, l => l.Contains("KSC reconciliation (rep)"));
        }

        // ---------- Coalescing regression (reviewer's P2 finding) ----------

        [Fact]
        public void ReconcileKsc_TwoPartPurchases_CoalescedEvent_NoFalseWarn()
        {
            // Two KSC part purchases back-to-back at the same UT (600 + 400). The store
            // coalesced them into ONE FundsChanged with summed delta -1000. Both actions
            // are already in the ledger. When the second reconcile runs it sums expected
            // across both ledger actions (1000) against the coalesced event (1000) and
            // stays silent. This pins the P2 "coalescing cross-attributes deltas" fix.
            var events = new List<GameStateEvent>
            {
                MakeKeyedFundsChanged(1000, 50000, 49000, "RnDPartPurchase")  // coalesced -1000
            };
            var action1 = new GameAction
            {
                UT = 1000,
                Type = GameActionType.FundsSpending,
                FundsSpendingSource = FundsSpendingSource.Other,
                FundsSpent = 600f,
                DedupKey = "solidBooster.v2"
            };
            var action2 = new GameAction
            {
                UT = 1000.02,  // within 0.1s coalesce window
                Type = GameActionType.FundsSpending,
                FundsSpendingSource = FundsSpendingSource.Other,
                FundsSpent = 400f,
                DedupKey = "fuelTankSmallFlat"
            };
            var ledger = new List<GameAction> { action1, action2 };

            // Reconcile the SECOND action (simulates OnKscSpending having added both).
            ReconcileKsc(events, ledger, action2, 1000.02);

            Assert.DoesNotContain(logLines, l => l.Contains("KSC reconciliation"));
        }

        [Fact]
        public void ReconcileKsc_TwoPartPurchases_CoalescedFirstActionAlsoSilent()
        {
            // Mirror of the above but from the first action's perspective.
            var events = new List<GameStateEvent>
            {
                MakeKeyedFundsChanged(1000, 50000, 49000, "RnDPartPurchase")  // coalesced -1000
            };
            var action1 = new GameAction
            {
                UT = 1000,
                Type = GameActionType.FundsSpending,
                FundsSpendingSource = FundsSpendingSource.Other,
                FundsSpent = 600f,
                DedupKey = "a"
            };
            var action2 = new GameAction
            {
                UT = 1000.05,
                Type = GameActionType.FundsSpending,
                FundsSpendingSource = FundsSpendingSource.Other,
                FundsSpent = 400f,
                DedupKey = "b"
            };
            var ledger = new List<GameAction> { action1, action2 };

            ReconcileKsc(events, ledger, action1, 1000);

            Assert.DoesNotContain(logLines, l => l.Contains("KSC reconciliation"));
        }

        // ---------- Windowing: aggregation scoped to coalesce window ----------
        //
        // Round-3 review: the aggregation window must match GameStateStore.AddEvent's
        // coalesce threshold (0.1 s). Two same-key events 0.1-0.5 s apart remain as
        // SEPARATE entries in the store; summing them across a wider window would
        // let opposing per-action errors cancel out silently.

        [Fact]
        public void ReconcileKsc_EventOutsideEpsilon_LogsMissingEventWarn()
        {
            // A correctly-keyed FundsChanged 1.0 s before the action is far outside the
            // 0.1 s matcher window. Action's expected -600 finds nothing → missing-event WARN.
            var events = new List<GameStateEvent>
            {
                MakeKeyedFundsChanged(1000 - 1.0, 50000, 49400, "RnDPartPurchase")
            };
            var action = new GameAction
            {
                UT = 1000,
                Type = GameActionType.FundsSpending,
                FundsSpendingSource = FundsSpendingSource.Other,
                FundsSpent = 600f,
                DedupKey = "solidBooster.v2"
            };
            var ledger = new List<GameAction> { action };

            ReconcileKsc(events, ledger, action, 1000);

            Assert.Contains(logLines, l =>
                l.Contains("KSC reconciliation (funds)") &&
                l.Contains("no matching"));
        }

        [Fact]
        public void ReconcileKsc_TwoSameKeyEvents_0p3sApart_NotAggregated()
        {
            // Two RnDPartPurchase events 0.3 s apart stay as SEPARATE entries in the store
            // (GameStateStore coalesces only within 0.1 s). Each action must pair with its
            // own event, not see the sum. This pins the round-3 P2 fix: the aggregation
            // window must equal the coalesce window.
            var events = new List<GameStateEvent>
            {
                MakeKeyedFundsChanged(1000.0, 50000, 49400, "RnDPartPurchase"),   // -600
                MakeKeyedFundsChanged(1000.3, 49400, 49000, "RnDPartPurchase")    // -400
            };
            var action1 = new GameAction
            {
                UT = 1000.0,
                Type = GameActionType.FundsSpending,
                FundsSpendingSource = FundsSpendingSource.Other,
                FundsSpent = 600f,
                DedupKey = "solidBooster.v2"
            };
            var action2 = new GameAction
            {
                UT = 1000.3,
                Type = GameActionType.FundsSpending,
                FundsSpendingSource = FundsSpendingSource.Other,
                FundsSpent = 400f,
                DedupKey = "fuelTankSmallFlat"
            };
            var ledger = new List<GameAction> { action1, action2 };

            // Action1's 0.1 s window [999.9, 1000.1] includes only event1 and action1 —
            // event2 at 1000.3 and action2 at 1000.3 are outside.
            ReconcileKsc(events, ledger, action1, 1000.0);
            Assert.DoesNotContain(logLines, l => l.Contains("KSC reconciliation"));

            // Action2's 0.1 s window [1000.2, 1000.4] includes only event2 and action2.
            ReconcileKsc(events, ledger, action2, 1000.3);
            Assert.DoesNotContain(logLines, l => l.Contains("KSC reconciliation"));
        }

        [Fact]
        public void ReconcileKsc_TwoSameKeyEvents_0p3sApart_OpposingErrors_BothWarn()
        {
            // The round-3 regression case. Action1 expected=-600 but observed=-500
            // (mismatch +100); Action2 expected=-400 but observed=-500 (mismatch -100).
            // Under the old 0.5 s aggregation the two errors cancelled and the matcher
            // stayed silent. With the tightened 0.1 s window each action reconciles
            // against its own event and both mismatches fire.
            var events = new List<GameStateEvent>
            {
                MakeKeyedFundsChanged(1000.0, 50000, 49500, "RnDPartPurchase"),   // -500
                MakeKeyedFundsChanged(1000.3, 49500, 49000, "RnDPartPurchase")    // -500
            };
            var action1 = new GameAction
            {
                UT = 1000.0,
                Type = GameActionType.FundsSpending,
                FundsSpendingSource = FundsSpendingSource.Other,
                FundsSpent = 600f,      // expected -600 vs observed -500
                DedupKey = "a"
            };
            var action2 = new GameAction
            {
                UT = 1000.3,
                Type = GameActionType.FundsSpending,
                FundsSpendingSource = FundsSpendingSource.Other,
                FundsSpent = 400f,      // expected -400 vs observed -500
                DedupKey = "b"
            };
            var ledger = new List<GameAction> { action1, action2 };

            ReconcileKsc(events, ledger, action1, 1000.0);
            Assert.Contains(logLines, l =>
                l.Contains("KSC reconciliation (funds)") &&
                l.Contains("delta mismatch"));

            logLines.Clear();
            ReconcileKsc(events, ledger, action2, 1000.3);
            Assert.Contains(logLines, l =>
                l.Contains("KSC reconciliation (funds)") &&
                l.Contains("delta mismatch"));
        }

        [Fact]
        public void ReconcileKsc_EventJustInsideWindow_NoWarn()
        {
            // Pins the inclusive-boundary behaviour: an event well under 0.1 s from the
            // action's UT pairs silently. The matcher rejects via `Math.Abs(diff) > 0.1`,
            // mirroring GameStateStore.AddEvent's `<= ResourceCoalesceEpsilon` gate. Use
            // 0.09 s rather than exactly 0.1 s to avoid double-precision round-off drama
            // (1000.1 - 1000.0 is actually 0.10000000000002274, not 0.1).
            var events = new List<GameStateEvent>
            {
                MakeKeyedFundsChanged(1000.09, 50000, 49400, "RnDPartPurchase")  // +0.09 s
            };
            var action = new GameAction
            {
                UT = 1000.0,
                Type = GameActionType.FundsSpending,
                FundsSpendingSource = FundsSpendingSource.Other,
                FundsSpent = 600f,
                DedupKey = "solidBooster.v2"
            };
            var ledger = new List<GameAction> { action };

            ReconcileKsc(events, ledger, action, 1000.0);

            Assert.DoesNotContain(logLines, l => l.Contains("KSC reconciliation"));
        }

        [Fact]
        public void ReconcileKsc_EventJustOutsideBoundary_WarnsMissing()
        {
            // Companion to the inside test: 0.11 s is comfortably past the 0.1 s window.
            // If the code ever widens the window back to 0.5 s (the round-3 regression),
            // this test stops flagging the expected miss.
            var events = new List<GameStateEvent>
            {
                MakeKeyedFundsChanged(1000.0 + 0.11, 50000, 49400, "RnDPartPurchase")
            };
            var action = new GameAction
            {
                UT = 1000.0,
                Type = GameActionType.FundsSpending,
                FundsSpendingSource = FundsSpendingSource.Other,
                FundsSpent = 600f,
                DedupKey = "solidBooster.v2"
            };
            var ledger = new List<GameAction> { action };

            ReconcileKsc(events, ledger, action, 1000.0);

            Assert.Contains(logLines, l =>
                l.Contains("KSC reconciliation (funds)") &&
                l.Contains("no matching"));
        }

        // ---------- No-resource-impact + defensive ----------

        [Fact]
        public void ReconcileKsc_KerbalAssignment_NoReconciliation()
        {
            // Non-resource action types short-circuit — no WARN, no VERBOSE skip.
            var events = new List<GameStateEvent>
            {
                MakeKeyedFundsChanged(4000, 0, 12345, "None")  // entirely unrelated
            };
            var action = new GameAction
            {
                UT = 4000,
                Type = GameActionType.KerbalAssignment,
                KerbalName = "Jeb"
            };
            var ledger = new List<GameAction> { action };

            ReconcileKsc(events, ledger, action, 4000);

            Assert.DoesNotContain(logLines, l => l.Contains("KSC reconciliation"));
        }

        [Fact]
        public void ReconcileKsc_NullEvents_WarnsMissingMatch()
        {
            // Defensive: null events list is handled without throwing. The untransformed
            // action still expects a paired event, so WARN fires.
            var action = new GameAction
            {
                UT = 5000,
                Type = GameActionType.FundsSpending,
                FundsSpendingSource = FundsSpendingSource.Other,
                FundsSpent = 100f,
                DedupKey = "part"
            };
            var ledger = new List<GameAction> { action };

            LedgerOrchestrator.ReconcileKscAction(null, ledger, action, ut: 5000);

            Assert.Contains(logLines, l =>
                l.Contains("KSC reconciliation (funds)") &&
                l.Contains("no matching"));
        }

        [Fact]
        public void ReconcileKsc_NullLedgerActions_FallsBackToSingleAction()
        {
            // If the caller passes a null ledger list, the matcher must still reconcile
            // the given action against the events (using its own expected delta).
            var events = new List<GameStateEvent>
            {
                MakeKeyedFundsChanged(6000, 10000, 9400, "RnDPartPurchase")  // -600
            };
            var action = new GameAction
            {
                UT = 6000,
                Type = GameActionType.FundsSpending,
                FundsSpendingSource = FundsSpendingSource.Other,
                FundsSpent = 600f,
                DedupKey = "part"
            };

            LedgerOrchestrator.ReconcileKscAction(events, null, action, ut: 6000);

            Assert.DoesNotContain(logLines, l => l.Contains("KSC reconciliation"));
        }

        // ---------- ClassifyAction direct tests ----------

        [Fact]
        public void ClassifyAction_PartPurchase_UntransformedWithRnDPartPurchaseKey()
        {
            var a = new GameAction
            {
                Type = GameActionType.FundsSpending,
                FundsSpendingSource = FundsSpendingSource.Other,
                FundsSpent = 600f
            };
            var exp = LedgerOrchestrator.ClassifyAction(a);
            Assert.Equal(KscActionExpectationClassifier.KscReconcileClass.Untransformed, exp.Class);
            Assert.Equal(1, exp.LegCount);
            Assert.True(exp.FundsLeg.IsPresent);
            Assert.Equal(GameStateEventType.FundsChanged, exp.FundsLeg.EventType);
            Assert.Equal("RnDPartPurchase", exp.FundsLeg.ExpectedReasonKey);
            Assert.Equal(-600, exp.FundsLeg.ExpectedDelta);
            Assert.Empty(logLines);
        }

        // Fails if: a cost-bearing untransformed arm reads the wrong action
        // field or names the wrong reason key. These four arms have no direct
        // classifier pin, and ReconcileKscExpectationLeg short-circuits on
        // |expected| <= tolerance (KscActionReconciler), so an arm that reads
        // an always-zero field (e.g. FundsSpent on a FacilityUpgrade) reports
        // nothing and ships green through the KSC reconciliation cells.
        [Theory]
        [InlineData(GameActionType.FacilityUpgrade, 75000f, "StructureConstruction", -75000.0)]
        [InlineData(GameActionType.FacilityRepair, 25000f, "StructureRepair", -25000.0)]
        [InlineData(GameActionType.KerbalHire, 62113f, "CrewRecruited", -62113.0)]
        [InlineData(GameActionType.ContractAccept, 2000f, "ContractAdvance", 2000.0)]
        public void ClassifyAction_CostBearingUntransformedArms_KeysAndDeltas(
            GameActionType type, float amount, string expectedKey, double expectedDelta)
        {
            var a = new GameAction { Type = type };
            switch (type)
            {
                case GameActionType.FacilityUpgrade:
                case GameActionType.FacilityRepair:
                    a.FacilityCost = amount;
                    break;
                case GameActionType.KerbalHire:
                    a.HireCost = amount;
                    break;
                case GameActionType.ContractAccept:
                    a.AdvanceFunds = amount;
                    break;
            }

            var exp = LedgerOrchestrator.ClassifyAction(a);

            Assert.Equal(KscActionExpectationClassifier.KscReconcileClass.Untransformed, exp.Class);
            Assert.Equal(1, exp.LegCount);
            Assert.True(exp.FundsLeg.IsPresent);
            Assert.Equal(GameStateEventType.FundsChanged, exp.FundsLeg.EventType);
            Assert.Equal(expectedKey, exp.FundsLeg.ExpectedReasonKey);
            Assert.Equal(expectedDelta, exp.FundsLeg.ExpectedDelta);
        }

        [Fact]
        public void ClassifyAction_ContractComplete_Transformed()
        {
            var a = new GameAction
            {
                Type = GameActionType.ContractComplete,
                FundsReward = 5000f,
                RepReward = 10f
            };
            var exp = LedgerOrchestrator.ClassifyAction(a);
            Assert.Equal(KscActionExpectationClassifier.KscReconcileClass.Transformed, exp.Class);
            Assert.False(string.IsNullOrEmpty(exp.SkipReason));
        }

        [Fact]
        public void ClassifyAction_KerbalAssignment_NoResourceImpact()
        {
            var a = new GameAction { Type = GameActionType.KerbalAssignment };
            var exp = LedgerOrchestrator.ClassifyAction(a);
            Assert.Equal(KscActionExpectationClassifier.KscReconcileClass.NoResourceImpact, exp.Class);
        }

        [Fact]
        public void ClassifyAction_StrategyActivate_ThreeResourceSetupCost_ThreeLegs()
        {
            var a = new GameAction
            {
                Type = GameActionType.StrategyActivate,
                SetupCost = 100000f,
                SetupScienceCost = 5f,
                SetupReputationCost = 10f
            };

            var exp = LedgerOrchestrator.ClassifyAction(a);

            Assert.Equal(KscActionExpectationClassifier.KscReconcileClass.Untransformed, exp.Class);
            Assert.Equal(3, exp.LegCount);
            Assert.True(exp.FundsLeg.IsPresent);
            Assert.True(exp.ScienceLeg.IsPresent);
            Assert.True(exp.ReputationLeg.IsPresent);
            Assert.Equal(GameStateEventType.FundsChanged, exp.FundsLeg.EventType);
            Assert.Equal(GameStateEventType.ScienceChanged, exp.ScienceLeg.EventType);
            Assert.Equal(GameStateEventType.ReputationChanged, exp.ReputationLeg.EventType);
            Assert.Equal("StrategySetup", exp.FundsLeg.ExpectedReasonKey);
            Assert.Equal("StrategySetup", exp.ScienceLeg.ExpectedReasonKey);
            Assert.Equal("StrategySetup", exp.ReputationLeg.ExpectedReasonKey);
            Assert.Equal(-100000.0, exp.FundsLeg.ExpectedDelta);
            Assert.Equal(-5.0, exp.ScienceLeg.ExpectedDelta);
            Assert.Equal(-10.0, exp.ReputationLeg.ExpectedDelta);
            Assert.Equal(KscActionExpectationClassifier.KscExpectationLegMode.ReputationCurve, exp.ReputationLeg.Mode);
            Assert.Empty(logLines);
        }

        [Fact]
        public void ClassifyAction_StrategyActivate_FundsOnly_OneLeg()
        {
            var a = new GameAction
            {
                Type = GameActionType.StrategyActivate,
                SetupCost = 25000f,
                SetupScienceCost = 0f,
                SetupReputationCost = 0f
            };

            var exp = LedgerOrchestrator.ClassifyAction(a);

            Assert.Equal(KscActionExpectationClassifier.KscReconcileClass.Untransformed, exp.Class);
            Assert.Equal(1, exp.LegCount);
            Assert.True(exp.FundsLeg.IsPresent);
            Assert.False(exp.ScienceLeg.IsPresent);
            Assert.False(exp.ReputationLeg.IsPresent);
            Assert.Equal(-25000.0, exp.FundsLeg.ExpectedDelta);
            Assert.Empty(logLines);
        }

        // ---------- #448 / #451: part-purchase zero-delta bypass path ----------

        [Fact]
        public void ReconcileKsc_PartPurchase_ZeroCost_NoMatchingEvent_Silent()
        {
            // Stock bypass=true careers do not pay part entry costs at all. The
            // PartPurchased event now records FundsSpent=0 in that mode, so the
            // reconciler should short-circuit on the zero expected delta without
            // looking for a paired FundsChanged(RnDPartPurchase) event.
            var events = new List<GameStateEvent>();
            var action = new GameAction
            {
                UT = 201.3,
                Type = GameActionType.FundsSpending,
                FundsSpendingSource = FundsSpendingSource.Other,
                FundsSpent = 0f,
                DedupKey = "solidBooster.v2"
            };
            var ledger = new List<GameAction> { action };

            ReconcileKsc(events, ledger, action, 201.3);

            Assert.DoesNotContain(logLines, l => l.Contains("KSC reconciliation"));
        }

        // DELETED (2026-09-16 test-quality audit, F-ledger-career-001-04):
        // ClassifyAction_PartPurchase_BypassOff_StaysUntransformed installed the bypass
        // provider and then asserted the same four classifier facts as
        // ClassifyAction_PartPurchase_UntransformedWithRnDPartPurchaseKey above.
        // KscActionExpectationClassifier never reads
        // GameStateRecorder.BypassEntryPurchaseAfterResearchProviderForTesting - the
        // provider only reaches recorder, store and patcher call sites - so the setup was
        // inert and the cell was a copy. The bypass branch itself is pinned where it
        // lives: GameStateRecorderLedgerTests.ComputePartPurchaseFundsSpent_BypassOn_ReturnsZero
        // and ..._BypassOff_ReturnsEntryCost.

        [Fact]
        public void ReconcileKsc_PartPurchase_BypassOff_NoMatchingEvent_StillWarns()
        {
            // Inverse: under Bypass=false KSP would fire FundsChanged(RnDPartPurchase),
            // so a missing event is still a real diagnostic — the reconciler should
            // emit the existing "no matching" WARN.
            try
            {
                GameStateRecorder.BypassEntryPurchaseAfterResearchProviderForTesting = () => false;

                var events = new List<GameStateEvent>();
                var action = new GameAction
                {
                    UT = 201.3,
                    Type = GameActionType.FundsSpending,
                    FundsSpendingSource = FundsSpendingSource.Other,
                    FundsSpent = 150f,
                    DedupKey = "solidBooster.v2"
                };
                var ledger = new List<GameAction> { action };

                ReconcileKsc(events, ledger, action, 201.3);

                Assert.Contains(logLines, l =>
                    l.Contains("[LedgerOrchestrator]") &&
                    l.Contains("KSC reconciliation (funds)") &&
                    l.Contains("FundsSpending") &&
                    l.Contains("RnDPartPurchase") &&
                    l.Contains("no matching"));
            }
            finally
            {
                GameStateRecorder.BypassEntryPurchaseAfterResearchProviderForTesting = null;
            }
        }

        [Fact]
        public void ReconcileKsc_PartPurchase_EntryCostMatched_NoWarn()
        {
            // The matching half of the #451 pair: the action's expected delta (-entryCost)
            // equals the event's observed delta, so the reconciler stays silent.
            //
            // The #451 pin itself - "the recorder charges entryCost, not part.cost" - is
            // NOT here and cannot be: both sides of this cell are hand-seeded, so a
            // recorder that went back to part.cost would seed both at 450 and stay green.
            // It lives at the recorder seam, in
            // GameStateRecorderLedgerTests.ComputePartPurchaseFundsSpent_BypassOff_ReturnsEntryCost.
            // The bypass provider is not installed either: nothing on the reconcile path
            // reads it. What this cell and its mismatching sibling below pin is the
            // reconciler's own delta comparison.

            // solidBooster.v2 numbers from the bug report: cost=450, entryCost=800.
            var events = new List<GameStateEvent>
            {
                MakeKeyedFundsChanged(1500, 50000, 49200, "RnDPartPurchase")  // -800
            };
            var action = new GameAction
            {
                UT = 1500,
                Type = GameActionType.FundsSpending,
                FundsSpendingSource = FundsSpendingSource.Other,
                FundsSpent = 800f,                        // entryCost, post-#451
                DedupKey = "solidBooster.v2"
            };
            var ledger = new List<GameAction> { action };

            ReconcileKsc(events, ledger, action, 1500);

            Assert.DoesNotContain(logLines, l =>
                l.Contains("[LedgerOrchestrator]") &&
                l.Contains("KSC reconciliation (funds)"));
        }

        // The mirror: the PRE-#451 shape, where the action carried part.cost (450) and the
        // event carried the entry cost KSP actually charged (-800). Without this cell the
        // silence asserted above is unfalsifiable - a reconciler that never compared
        // deltas at all would satisfy it.
        [Fact]
        public void ReconcileKsc_PartPurchase_PartCostAgainstEntryCostEvent_WarnsDeltaMismatch()
        {
            var events = new List<GameStateEvent>
            {
                MakeKeyedFundsChanged(1500, 50000, 49200, "RnDPartPurchase")  // -800
            };
            var action = new GameAction
            {
                UT = 1500,
                Type = GameActionType.FundsSpending,
                FundsSpendingSource = FundsSpendingSource.Other,
                FundsSpent = 450f,                        // part.cost, pre-#451
                DedupKey = "solidBooster.v2"
            };
            var ledger = new List<GameAction> { action };

            ReconcileKsc(events, ledger, action, 1500);

            Assert.Contains(logLines, l =>
                l.Contains("[LedgerOrchestrator]") &&
                l.Contains("KSC reconciliation (funds)") &&
                l.Contains("RnDPartPurchase") &&
                l.Contains("delta mismatch"));
        }

        // An editor / R&D purchase also buys the part's identical parts: stock fires
        // OnPartPurchased for each with costsFunds false, and Funding.onPartPurchased
        // debits only the paid part, so the window holds ONE RnDPartPurchase debit of the
        // paid entry cost. The rows come from the recorder's own builder (not hand-set
        // amounts), so a capture that charged the identical part again would sum to
        // 2 x 1600 here and red.
        private static List<GameAction> IdenticalPairFromCapture(bool identicalCostsFunds)
        {
            var paid = GameStateRecorder.CreatePartPurchasedEvent(
                "mk1pod.v2", 1600f, false, 1500, currentFunds: 48400);
            var identical = GameStateRecorder.CreatePartPurchasedEvent(
                "mk1pod", 1600f, false, 1500, currentFunds: 48400, costsFunds: identicalCostsFunds);
            return new List<GameAction>
            {
                GameStateEventConverter.ConvertEvent(paid, null),
                GameStateEventConverter.ConvertEvent(identical, null)
            };
        }

        [Fact]
        public void ReconcileKsc_IdenticalPartBoughtFree_SumsToTheOneStockDebit_NoWarn()
        {
            var events = new List<GameStateEvent>
            {
                MakeKeyedFundsChanged(1500, 50000, 48400, "RnDPartPurchase")  // -1600, once
            };
            var ledger = IdenticalPairFromCapture(identicalCostsFunds: false);

            Assert.Equal(1600f, ledger[0].FundsSpent);
            Assert.Equal(0f, ledger[1].FundsSpent);
            ReconcileKsc(events, ledger, ledger[0], 1500);
            ReconcileKsc(events, ledger, ledger[1], 1500);

            Assert.DoesNotContain(logLines, l =>
                l.Contains("[LedgerOrchestrator]") &&
                l.Contains("KSC reconciliation (funds)"));
        }

        // The mirror: the pre-fix capture charged the identical part its full entry cost,
        // so the window's rows sum to twice the one debit stock made.
        [Fact]
        public void ReconcileKsc_IdenticalPartChargedAgain_WarnsAgainstTheOneStockDebit()
        {
            var events = new List<GameStateEvent>
            {
                MakeKeyedFundsChanged(1500, 50000, 48400, "RnDPartPurchase")  // -1600, once
            };
            var ledger = IdenticalPairFromCapture(identicalCostsFunds: true);

            ReconcileKsc(events, ledger, ledger[0], 1500);

            Assert.Contains(logLines, l =>
                l.Contains("[LedgerOrchestrator]") &&
                l.Contains("KSC reconciliation (funds)") &&
                l.Contains("RnDPartPurchase"));
        }

        #region #440 post-walk tests

        // ================================================================
        // #440 Phase E2 -- post-walk reconciliation for strategy-transformed
        // and curve-applied reward types. The new LedgerOrchestrator.
        // ReconcilePostWalk pairs the derived Transformed*/EffectiveRep/
        // EffectiveScience values (set by RecalculationEngine.Recalculate)
        // against live KSP deltas captured in GameStateStore.Events.
        //
        // Gate zero: `PostWalk_ReputationCurveMatchesKsp` must pass before
        // any rep-leg test is trustworthy -- it pins our curve output
        // against the Spike A decompile of KSP's addReputation_granular.
        // ================================================================

        // Reference values for the Spike A KSP decompile of addReputation_granular +
        // the reputationAddition / reputationSubtraction AnimationCurve keyframes (see
        // docs/dev/done/game-actions/game-actions-spike-findings.md). If these change,
        // the curve has drifted.
        //
        // RE-MEASURED 2026-08-20, and the provenance caveat matters. These were never an
        // independent capture of KSP's OUTPUT: the original note said in its own second
        // sentence that they were "computed offline against the exact keyframes AND
        // ALGORITHM in ReputationModule.cs". So they encoded whatever that algorithm did,
        // including its defect - which is precisely why this gate-zero cell did not catch
        // CAREER-MILESTONE-REP-AWARD-RECONSTRUCTS-LOW, where the granular loop's final
        // residual step was sized from the nominal step count instead of the accumulated
        // POST-CURVE actual and therefore never fired for an integer award.
        //
        // The corrected values below are recomputed the same way against the FIXED
        // algorithm, so this cell keeps exactly the drift-detector role it always had and
        // claims no more than it ever did. What DOES independently corroborate the fixed
        // algorithm against KSP's own numbers is the pair of career-replay suites, which
        // diff a reconstruction against pools KSP itself wrote to disk: two +1 milestone
        // awards now land on the save's own 1.99999881 (C2CareerPostFix), and C2Career's
        // long-standing -0.00364 reputation divergence closed to -1.7e-09.
        //
        // The largest movement is the +50-at-rep-500 row (23.845410 -> 35.555260): the
        // residual there is a full 26 points of curve loss that the top-up now delivers.
        private const float KspRefDelta_Nominal25_Rep0   = 24.999980f;
        private const float KspRefDelta_Nominal10_Rep200 =  9.970324f;
        private const float KspRefDelta_NegNom5_Rep150   = -5.017197f;
        private const float KspRefDelta_Nominal50_Rep500 = 35.555260f;

        [Fact]
        public void PostWalk_ReputationCurveMatchesKsp()
        {
            // Gate zero: feed known (nominal rep, runningRep) tuples into the curve
            // and assert output matches the KSP-decompile reference within 0.1.
            // If this fails, the curve has drifted and #440 rep-leg reconciliation
            // would false-WARN on every contract completion.

            var r1 = ReputationModule.ApplyReputationCurve(25f, 0f);
            var r2 = ReputationModule.ApplyReputationCurve(10f, 200f);
            var r3 = ReputationModule.ApplyReputationCurve(-5f, 150f);
            var r4 = ReputationModule.ApplyReputationCurve(50f, 500f);

            const float tol = 0.1f;
            Assert.InRange(r1.actualDelta, KspRefDelta_Nominal25_Rep0   - tol, KspRefDelta_Nominal25_Rep0   + tol);
            Assert.InRange(r2.actualDelta, KspRefDelta_Nominal10_Rep200 - tol, KspRefDelta_Nominal10_Rep200 + tol);
            Assert.InRange(r3.actualDelta, KspRefDelta_NegNom5_Rep150   - tol, KspRefDelta_NegNom5_Rep150   + tol);
            Assert.InRange(r4.actualDelta, KspRefDelta_Nominal50_Rep500 - tol, KspRefDelta_Nominal50_Rep500 + tol);

            // Log-capture assertion: invoke ProcessRepEarning so the module logs a
            // VERBOSE line, and assert the log shape carries the curve output. This
            // ties the curve-fidelity assertion to an observable log line consumed
            // by the reconcile hook's diagnostic path.
            var action = new GameAction
            {
                UT = 100,
                Type = GameActionType.ReputationEarning,
                NominalRep = 25f,
                RepSource = ReputationSource.Other
            };
            var module = new ReputationModule();
            module.ProcessAction(action);

            Assert.InRange(action.EffectiveRep,
                KspRefDelta_Nominal25_Rep0 - tol,
                KspRefDelta_Nominal25_Rep0 + tol);
            Assert.Contains(logLines, l =>
                l.Contains("[Reputation]") && l.Contains("RepEarning") && l.Contains("effective="));
        }

        // ---------- ContractComplete: all three legs match -> no WARN ----------

        [Fact]
        public void PostWalk_ContractComplete_AllLegsMatch_NoWarn()
        {
            var events = new List<GameStateEvent>
            {
                MakeKeyedFundsChanged(500, 20000, 24700, "ContractReward"),   // +4700
                MakeKeyedRepChanged(500, 0, 7, "ContractReward"),             // +7
                MakeKeyedScienceChanged(500, 0, 3, "ContractReward")          // +3
            };
            var action = new GameAction
            {
                UT = 500,
                Type = GameActionType.ContractComplete,
                ContractId = "c1",
                Effective = true,
                TransformedFundsReward = 4700f,
                EffectiveRep = 7f,
                TransformedScienceReward = 3f
            };
            var actions = new List<GameAction> { action };

            LedgerOrchestrator.ReconcilePostWalk(events, actions, utCutoff: null);

            Assert.DoesNotContain(logLines, l => l.Contains("Earnings reconciliation (post-walk,"));
        }

        [Fact]
        public void PostWalk_ContractComplete_FundsMismatch_OnlyFundsWarn()
        {
            // Funds leg diverges by 500; rep and sci match. Only the funds WARN fires.
            var events = new List<GameStateEvent>
            {
                MakeKeyedFundsChanged(500, 20000, 24700, "ContractReward"),   // observed +4700
                MakeKeyedRepChanged(500, 0, 7, "ContractReward"),
                MakeKeyedScienceChanged(500, 0, 3, "ContractReward")
            };
            var action = new GameAction
            {
                UT = 500,
                Type = GameActionType.ContractComplete,
                ContractId = "c1",
                Effective = true,
                TransformedFundsReward = 5200f,   // diverges by +500
                EffectiveRep = 7f,
                TransformedScienceReward = 3f
            };
            var actions = new List<GameAction> { action };

            LedgerOrchestrator.ReconcilePostWalk(events, actions, utCutoff: null);

            Assert.Contains(logLines, l =>
                l.Contains("[LedgerOrchestrator]") &&
                l.Contains("Earnings reconciliation (post-walk, funds)") &&
                l.Contains("ContractComplete"));
            Assert.DoesNotContain(logLines, l => l.Contains("Earnings reconciliation (post-walk, rep)"));
            Assert.DoesNotContain(logLines, l => l.Contains("Earnings reconciliation (post-walk, sci)"));
        }

        [Fact]
        public void PostWalk_ContractComplete_RepMismatch_OnlyRepWarn()
        {
            var events = new List<GameStateEvent>
            {
                MakeKeyedFundsChanged(500, 20000, 24700, "ContractReward"),
                MakeKeyedRepChanged(500, 0, 12, "ContractReward"),            // observed +12
                MakeKeyedScienceChanged(500, 0, 3, "ContractReward")
            };
            var action = new GameAction
            {
                UT = 500,
                Type = GameActionType.ContractComplete,
                ContractId = "c1",
                Effective = true,
                TransformedFundsReward = 4700f,
                EffectiveRep = 7f,               // diverges from +12
                TransformedScienceReward = 3f
            };
            var actions = new List<GameAction> { action };

            LedgerOrchestrator.ReconcilePostWalk(events, actions, utCutoff: null);

            Assert.Contains(logLines, l =>
                l.Contains("Earnings reconciliation (post-walk, rep)") &&
                l.Contains("ContractComplete"));
            Assert.DoesNotContain(logLines, l => l.Contains("Earnings reconciliation (post-walk, funds)"));
            Assert.DoesNotContain(logLines, l => l.Contains("Earnings reconciliation (post-walk, sci)"));
        }

        [Fact]
        public void PostWalk_ContractComplete_SciMismatch_OnlySciWarn()
        {
            var events = new List<GameStateEvent>
            {
                MakeKeyedFundsChanged(500, 20000, 24700, "ContractReward"),
                MakeKeyedRepChanged(500, 0, 7, "ContractReward"),
                MakeKeyedScienceChanged(500, 0, 8.5, "ContractReward")       // observed +8.5
            };
            var action = new GameAction
            {
                UT = 500,
                Type = GameActionType.ContractComplete,
                ContractId = "c1",
                Effective = true,
                TransformedFundsReward = 4700f,
                EffectiveRep = 7f,
                TransformedScienceReward = 3f    // diverges from +8.5
            };
            var actions = new List<GameAction> { action };

            LedgerOrchestrator.ReconcilePostWalk(events, actions, utCutoff: null);

            Assert.Contains(logLines, l =>
                l.Contains("Earnings reconciliation (post-walk, sci)") &&
                l.Contains("ContractComplete"));
            Assert.DoesNotContain(logLines, l => l.Contains("Earnings reconciliation (post-walk, funds)"));
            Assert.DoesNotContain(logLines, l => l.Contains("Earnings reconciliation (post-walk, rep)"));
        }

        // ---------- ContractFail / ContractCancel (ContractPenalty key) ----------

        [Fact]
        public void PostWalk_ContractFail_RepCurve_NoWarn()
        {
            var events = new List<GameStateEvent>
            {
                MakeKeyedFundsChanged(800, 20000, 19000, "ContractPenalty"),  // -1000
                MakeKeyedRepChanged(800, 10, 7, "ContractPenalty")            // -3 (curve-compressed)
            };
            var action = new GameAction
            {
                UT = 800,
                Type = GameActionType.ContractFail,
                ContractId = "c2",
                FundsPenalty = 1000f,
                RepPenalty = 5f,          // raw nominal
                EffectiveRep = -3f        // curve output
            };
            var actions = new List<GameAction> { action };

            LedgerOrchestrator.ReconcilePostWalk(events, actions, utCutoff: null);

            Assert.DoesNotContain(logLines, l => l.Contains("Earnings reconciliation (post-walk,"));
        }

        [Fact]
        public void PostWalk_ContractCancel_FundsAndRep_Match_NoWarn()
        {
            var events = new List<GameStateEvent>
            {
                MakeKeyedFundsChanged(900, 20000, 19500, "ContractPenalty"),  // -500
                MakeKeyedRepChanged(900, 10, 8, "ContractPenalty")            // -2
            };
            var action = new GameAction
            {
                UT = 900,
                Type = GameActionType.ContractCancel,
                ContractId = "c3",
                FundsPenalty = 500f,
                RepPenalty = 3f,
                EffectiveRep = -2f
            };
            var actions = new List<GameAction> { action };

            LedgerOrchestrator.ReconcilePostWalk(events, actions, utCutoff: null);

            Assert.DoesNotContain(logLines, l => l.Contains("Earnings reconciliation (post-walk,"));
        }

        // ---------- MilestoneAchievement (Progression key, Effective gate) ----------

        [Fact]
        public void PostWalk_MilestoneAchievement_EffectiveTrue_AllLegsMatch_NoWarn()
        {
            var events = new List<GameStateEvent>
            {
                MakeKeyedFundsChanged(600, 20000, 22000, "Progression"),     // +2000
                MakeKeyedRepChanged(600, 0, 4, "Progression"),               // +4
                MakeKeyedScienceChanged(600, 0, 6, "Progression")            // +6
            };
            var action = new GameAction
            {
                UT = 600,
                Type = GameActionType.MilestoneAchievement,
                MilestoneId = "FirstLaunch",
                Effective = true,
                MilestoneFundsAwarded = 2000f,
                MilestoneRepAwarded = 5f,     // nominal
                EffectiveRep = 4f,            // curve output
                MilestoneScienceAwarded = 6f
            };
            var actions = new List<GameAction> { action };

            LedgerOrchestrator.ReconcilePostWalk(events, actions, utCutoff: null);

            Assert.DoesNotContain(logLines, l => l.Contains("Earnings reconciliation (post-walk,"));
        }

        [Fact]
        public void PostWalk_MilestoneAchievement_OtherRecordingProgressionIgnored_NoWarn()
        {
            var events = new List<GameStateEvent>
            {
                MakeKeyedFundsChanged(600, 20000, 22880, "Progression", recordingId: "rec-parent"),
                MakeKeyedFundsChanged(600, 22880, 23360, "Progression", recordingId: "rec-child")
            };
            var action = new GameAction
            {
                UT = 600,
                Type = GameActionType.MilestoneAchievement,
                RecordingId = "rec-parent",
                MilestoneId = "RecordsSpeed",
                Effective = true,
                MilestoneFundsAwarded = 2880f
            };
            var actions = new List<GameAction> { action };

            LedgerOrchestrator.ReconcilePostWalk(events, actions, utCutoff: null);

            Assert.DoesNotContain(logLines, l => l.Contains("Earnings reconciliation (post-walk,"));
        }

        [Fact]
        public void PostWalk_MilestoneAchievement_NullTaggedSiblingDefersToTaggedScope_NoWarn()
        {
            // Mixed-scope edge for the #462 partial fix: a null-tagged legacy action
            // should still be allowed to match tagged store events when it is alone,
            // but it must not become the primary owner of a coalesced window that also
            // contains a tagged sibling. Otherwise list order decides whether the
            // aggregate re-folds sibling recordings back into the expected sum.
            var events = new List<GameStateEvent>
            {
                MakeKeyedFundsChanged(600, 20000, 20960, "Progression", recordingId: "rec-parent"),
                MakeKeyedFundsChanged(600, 20960, 21440, "Progression", recordingId: "rec-child")
            };
            var actions = new List<GameAction>
            {
                new GameAction
                {
                    UT = 600,
                    Type = GameActionType.MilestoneAchievement,
                    RecordingId = null,
                    MilestoneId = "Kerbin/SurfaceEVA (legacy)",
                    Effective = true,
                    MilestoneFundsAwarded = 960f
                },
                new GameAction
                {
                    UT = 600,
                    Type = GameActionType.MilestoneAchievement,
                    RecordingId = "rec-parent",
                    MilestoneId = "Kerbin/SurfaceEVA",
                    Effective = true,
                    MilestoneFundsAwarded = 960f
                }
            };

            LedgerOrchestrator.ReconcilePostWalk(events, actions, utCutoff: null);

            Assert.DoesNotContain(logLines, l => l.Contains("Earnings reconciliation (post-walk,"));
            Assert.Contains(logLines, l =>
                l.Contains("Post-walk match: MilestoneAchievement funds") &&
                l.Contains("id=Kerbin/SurfaceEVA"));
        }

        [Fact]
        public void PostWalk_ContractComplete_NullTaggedAction_MatchesTaggedEvent_NoWarn()
        {
            var events = new List<GameStateEvent>
            {
                MakeKeyedFundsChanged(500, 20000, 24700, "ContractReward", recordingId: "rec-parent")
            };
            var action = new GameAction
            {
                UT = 500,
                Type = GameActionType.ContractComplete,
                RecordingId = null,
                ContractId = "c-recovered",
                Effective = true,
                TransformedFundsReward = 4700f
            };
            var actions = new List<GameAction> { action };

            LedgerOrchestrator.ReconcilePostWalk(events, actions, utCutoff: null);

            Assert.DoesNotContain(logLines, l => l.Contains("Earnings reconciliation (post-walk,"));
        }

        [Fact]
        public void PostWalk_MilestoneAchievement_EffectiveFalseDuplicate_Skipped_NoWarn()
        {
            // The milestone was already credited (MilestonesModule fired the live
            // FundsChanged(Progression) of +2000); the walk produced a second,
            // Effective=false row for the same id. It sits at the live event's own UT, so
            // the live-coverage skip does NOT catch it, and its award DIVERGES from what
            // the store saw - the Effective gate is the only thing keeping post-walk from
            // reconciling 3000 against 2000 and WARNing.
            //
            // The duplicate is the only action in the list on purpose: a second, effective
            // milestone action in the same window would make BOTH rows ambiguous-coverage
            // skips (HasAmbiguousLiveCoverageOverlap), which would hide the gate again.
            var events = new List<GameStateEvent>
            {
                MakeKeyedFundsChanged(600, 20000, 22000, "Progression")      // +2000 already credited
            };
            var dupMilestone = new GameAction
            {
                UT = 600,
                Type = GameActionType.MilestoneAchievement,
                MilestoneId = "FirstLaunch",
                Effective = false,           // duplicate
                MilestoneFundsAwarded = 3000f
            };
            var actions = new List<GameAction> { dupMilestone };

            LedgerOrchestrator.ReconcilePostWalk(events, actions, utCutoff: null);

            Assert.DoesNotContain(logLines, l => l.Contains("Earnings reconciliation (post-walk,"));
        }

        [Fact]
        public void PostWalk_MilestoneAchievement_CoalescedWindow_MatchesOnce_NoWarn()
        {
            EnsureVisibleRecording("rec-mun");
            var events = new List<GameStateEvent>
            {
                new GameStateEvent
                {
                    ut = 19540.3,
                    eventType = GameStateEventType.MilestoneAchieved,
                    key = "Mun/Flyby",
                    recordingId = "rec-mun"
                },
                new GameStateEvent
                {
                    ut = 19540.3,
                    eventType = GameStateEventType.MilestoneAchieved,
                    key = "Kerbin/Escape",
                    recordingId = "rec-mun"
                },
                MakeKeyedFundsChanged(19540.3, 100000, 126200, "Progression", recordingId: "rec-mun"),
                MakeKeyedRepChanged(19540.3, 10, 13, "Progression", recordingId: "rec-mun"),
                MakeKeyedScienceChanged(19540.3, 2, 3, "Progression", recordingId: "rec-mun")
            };
            var actions = new List<GameAction>
            {
                new GameAction
                {
                    UT = 19540.3,
                    Type = GameActionType.MilestoneAchievement,
                    RecordingId = "rec-mun",
                    MilestoneId = "Mun/Flyby",
                    Effective = true,
                    MilestoneFundsAwarded = 13000f,
                    MilestoneRepAwarded = 1f,
                    EffectiveRep = 1f,
                    MilestoneScienceAwarded = 0f
                },
                new GameAction
                {
                    UT = 19540.3,
                    Type = GameActionType.MilestoneAchievement,
                    RecordingId = "rec-mun",
                    MilestoneId = "Kerbin/Escape",
                    Effective = true,
                    MilestoneFundsAwarded = 13200f,
                    MilestoneRepAwarded = 2f,
                    EffectiveRep = 2f,
                    MilestoneScienceAwarded = 1f
                }
            };

            LedgerOrchestrator.ReconcilePostWalk(events, actions, utCutoff: null);

            Assert.DoesNotContain(logLines, l => l.Contains("Earnings reconciliation (post-walk,"));
            var fundsMatches = logLines.FindAll(l =>
                l.Contains("Post-walk match: MilestoneAchievement funds"));
            var repMatches = logLines.FindAll(l =>
                l.Contains("Post-walk match: MilestoneAchievement rep"));
            var sciMatches = logLines.FindAll(l =>
                l.Contains("Post-walk match: MilestoneAchievement sci"));

            Assert.Single(fundsMatches);
            Assert.Single(repMatches);
            Assert.Single(sciMatches);
            Assert.Contains("ids=[Mun/Flyby, Kerbin/Escape] across 2 action(s)", fundsMatches[0]);
            Assert.Contains("ids=[Mun/Flyby, Kerbin/Escape] across 2 action(s)", repMatches[0]);
            Assert.Contains("id=Kerbin/Escape", sciMatches[0]);
        }

        [Fact]
        public void PostWalk_MilestoneAchievement_CoalescedWindow_MissingEvent_WarnsOncePerLeg()
        {
            EnsureVisibleRecording("rec-mun");
            var events = new List<GameStateEvent>
            {
                new GameStateEvent
                {
                    ut = 19540.3,
                    eventType = GameStateEventType.MilestoneAchieved,
                    key = "Mun/Flyby",
                    recordingId = "rec-mun"
                },
                new GameStateEvent
                {
                    ut = 19540.3,
                    eventType = GameStateEventType.MilestoneAchieved,
                    key = "Kerbin/Escape",
                    recordingId = "rec-mun"
                }
            };
            var actions = new List<GameAction>
            {
                new GameAction
                {
                    UT = 19540.3,
                    Type = GameActionType.MilestoneAchievement,
                    RecordingId = "rec-mun",
                    MilestoneId = "Mun/Flyby",
                    Effective = true,
                    MilestoneFundsAwarded = 13000f,
                    MilestoneRepAwarded = 1f,
                    EffectiveRep = 1f,
                    MilestoneScienceAwarded = 0f
                },
                new GameAction
                {
                    UT = 19540.3,
                    Type = GameActionType.MilestoneAchievement,
                    RecordingId = "rec-mun",
                    MilestoneId = "Kerbin/Escape",
                    Effective = true,
                    MilestoneFundsAwarded = 13200f,
                    MilestoneRepAwarded = 2f,
                    EffectiveRep = 2f,
                    MilestoneScienceAwarded = 1f
                }
            };

            LedgerOrchestrator.ReconcilePostWalk(events, actions, utCutoff: null);

            var fundsWarns = logLines.FindAll(l =>
                l.Contains("Earnings reconciliation (post-walk, funds)") &&
                l.Contains("MilestoneAchievement"));
            var repWarns = logLines.FindAll(l =>
                l.Contains("Earnings reconciliation (post-walk, rep)") &&
                l.Contains("MilestoneAchievement"));
            var sciWarns = logLines.FindAll(l =>
                l.Contains("Earnings reconciliation (post-walk, sci)") &&
                l.Contains("MilestoneAchievement"));

            Assert.Single(fundsWarns);
            Assert.Single(repWarns);
            Assert.Single(sciWarns);

            Assert.Contains("ids=[Mun/Flyby, Kerbin/Escape] across 2 action(s)", fundsWarns[0]);
            Assert.Contains("expected=26200.0", fundsWarns[0]);
            Assert.Contains("expected=3.0", repWarns[0]);
            Assert.Contains("expected=1.0", sciWarns[0]);
        }

        [Fact]
        public void PostWalk_MilestoneAchievement_CoalescedTinyScienceLegs_AggregateWarnsOnce()
        {
            EnsureVisibleRecording("rec-small");
            var events = new List<GameStateEvent>
            {
                new GameStateEvent
                {
                    ut = 600,
                    eventType = GameStateEventType.MilestoneAchieved,
                    key = "TinyA",
                    recordingId = "rec-small"
                },
                new GameStateEvent
                {
                    ut = 600,
                    eventType = GameStateEventType.MilestoneAchieved,
                    key = "TinyB",
                    recordingId = "rec-small"
                }
            };
            var actions = new List<GameAction>
            {
                new GameAction
                {
                    UT = 600,
                    Type = GameActionType.MilestoneAchievement,
                    RecordingId = "rec-small",
                    MilestoneId = "TinyA",
                    Effective = true,
                    MilestoneScienceAwarded = 0.1f
                },
                new GameAction
                {
                    UT = 600,
                    Type = GameActionType.MilestoneAchievement,
                    RecordingId = "rec-small",
                    MilestoneId = "TinyB",
                    Effective = true,
                    MilestoneScienceAwarded = 0.1f
                }
            };

            LedgerOrchestrator.ReconcilePostWalk(events, actions, utCutoff: null);

            var sciWarns = logLines.FindAll(l =>
                l.Contains("Earnings reconciliation (post-walk, sci)") &&
                l.Contains("MilestoneAchievement"));

            Assert.Single(sciWarns);
            Assert.Contains("ids=[TinyA, TinyB] across 2 action(s)", sciWarns[0]);
            Assert.Contains("expected=0.2", sciWarns[0]);
            Assert.DoesNotContain(logLines, l => l.Contains("Earnings reconciliation (post-walk, funds)"));
            Assert.DoesNotContain(logLines, l => l.Contains("Earnings reconciliation (post-walk, rep)"));
        }

        [Fact]
        public void PostWalk_MilestoneAchievement_NullTaggedLegacySibling_YieldsTaggedOwner_NoWarn()
        {
            var events = new List<GameStateEvent>
            {
                MakeKeyedFundsChanged(600, 20000, 22880, "Progression", recordingId: "rec-child")
            };
            var actions = new List<GameAction>
            {
                new GameAction
                {
                    UT = 600,
                    Type = GameActionType.MilestoneAchievement,
                    RecordingId = null,
                    MilestoneId = "RecordsSpeed-Legacy",
                    Effective = true,
                    MilestoneFundsAwarded = 2880f
                },
                new GameAction
                {
                    UT = 600,
                    Type = GameActionType.MilestoneAchievement,
                    RecordingId = "rec-child",
                    MilestoneId = "RecordsSpeed",
                    Effective = true,
                    MilestoneFundsAwarded = 2880f
                }
            };

            LedgerOrchestrator.ReconcilePostWalk(events, actions, utCutoff: null);

            Assert.DoesNotContain(logLines, l => l.Contains("Earnings reconciliation (post-walk,"));
            Assert.Contains(logLines, l =>
                l.Contains("Post-walk match: MilestoneAchievement funds") &&
                l.Contains("id=RecordsSpeed"));
            Assert.DoesNotContain(logLines, l =>
                l.Contains("Post-walk match: MilestoneAchievement funds") &&
                l.Contains("RecordsSpeed-Legacy"));
        }

        [Fact]
        public void PostWalk_MilestoneAchievement_PrunedByCommittedThreshold_Skipped_NoWarn()
        {
            MilestoneStore.AddMilestoneForTesting(new Milestone
            {
                MilestoneId = "m1",
                StartUT = 0,
                EndUT = 650,
                Committed = true,
                Events = new List<GameStateEvent>
                {
                    new GameStateEvent
                    {
                        ut = 650,
                        eventType = GameStateEventType.TechResearched,
                        key = "m1-seed"
                    }
                }
            });

            var action = new GameAction
            {
                UT = 600,
                Type = GameActionType.MilestoneAchievement,
                MilestoneId = "FirstLaunch",
                Effective = true,
                MilestoneFundsAwarded = 2000f
            };

            // A live Progression credit at the action's own UT with a divergent delta:
            // without the prune-threshold skip the action reconciles 2000 against 123 and
            // WARNs, so the threshold is the sole reason this stays silent.
            var events = new List<GameStateEvent>
            {
                MakeKeyedFundsChanged(600, 20000, 20123, "Progression")
            };

            LedgerOrchestrator.ReconcilePostWalk(
                events,
                new List<GameAction> { action },
                utCutoff: null);

            Assert.DoesNotContain(logLines, l => l.Contains("Earnings reconciliation (post-walk,"));
            Assert.Contains(logLines, l =>
                l.Contains("Post-walk live-coverage skip: MilestoneAchievement") &&
                l.Contains("ut is at/below live prune threshold=650.0"));
        }

        [Fact]
        public void PostWalk_MilestoneAchievement_WithoutLiveSourceAnchorInNewEpoch_Skipped_NoWarn()
        {
            var laterMilestone = new GameStateEvent
            {
                ut = 100,
                eventType = GameStateEventType.MilestoneAchieved,
                key = "LaterMilestone"
            };
            GameStateStore.AddEvent(ref laterMilestone);
            var laterFunds = MakeKeyedFundsChanged(100, 0, 500, "Progression");
            GameStateStore.AddEvent(ref laterFunds);
            var action = new GameAction
            {
                UT = 50,
                Type = GameActionType.MilestoneAchievement,
                MilestoneId = "FirstLaunch",
                Effective = true,
                MilestoneFundsAwarded = 800f
            };

            LedgerOrchestrator.ReconcilePostWalk(
                GameStateStore.Events,
                new List<GameAction> { action },
                utCutoff: null);

            Assert.DoesNotContain(logLines, l => l.Contains("Earnings reconciliation (post-walk,"));
        }

        [Fact]
        public void PostWalk_MilestoneAchievement_WithLiveSourceAnchorInNewEpoch_MissingFundsEvent_Warns()
        {
            var originalCulture = Thread.CurrentThread.CurrentCulture;
            var originalUICulture = Thread.CurrentThread.CurrentUICulture;
            try
            {
                Thread.CurrentThread.CurrentCulture = CultureInfo.GetCultureInfo("ro-RO");
                Thread.CurrentThread.CurrentUICulture = CultureInfo.GetCultureInfo("ro-RO");

                var milestoneEvt = new GameStateEvent
                {
                    ut = 50,
                    eventType = GameStateEventType.MilestoneAchieved,
                    key = "FirstLaunch"
                };
                GameStateStore.AddEvent(ref milestoneEvt);
                var action = new GameAction
                {
                    UT = 50,
                    Type = GameActionType.MilestoneAchievement,
                    MilestoneId = "FirstLaunch",
                    Effective = true,
                    MilestoneFundsAwarded = 800f
                };

                LedgerOrchestrator.ReconcilePostWalk(
                    GameStateStore.Events,
                    new List<GameAction> { action },
                    utCutoff: null);

                Assert.Contains(logLines, l =>
                    l.Contains("Earnings reconciliation (post-walk, funds)") &&
                    l.Contains("FirstLaunch") &&
                    l.Contains("expected=800.0") &&
                    l.Contains("within 0.1s of ut=50.0"));
                Assert.DoesNotContain(logLines, l => l.Contains("expected=800,0"));
                Assert.DoesNotContain(logLines, l => l.Contains("within 0,1s of ut=50,0"));
            }
            finally
            {
                Thread.CurrentThread.CurrentCulture = originalCulture;
                Thread.CurrentThread.CurrentUICulture = originalUICulture;
            }
        }

        [Fact]
        public void PostWalk_MilestoneAchievement_WithLiveFundsButNoSourceAnchorInNewEpoch_DoesNotSkip()
        {
            var liveFunds = MakeKeyedFundsChanged(50, 0, 800, "Progression");
            GameStateStore.AddEvent(ref liveFunds);
            var action = new GameAction
            {
                UT = 50,
                Type = GameActionType.MilestoneAchievement,
                MilestoneId = "FirstLaunch",
                Effective = true,
                MilestoneFundsAwarded = 800f
            };

            LedgerOrchestrator.ReconcilePostWalk(
                GameStateStore.Events,
                new List<GameAction> { action },
                utCutoff: null);

            Assert.DoesNotContain(logLines, l => l.Contains("Earnings reconciliation (post-walk,"));
            Assert.Contains(logLines, l => l.Contains("Post-walk reconcile: actions=1"));
        }

        [Fact]
        public void PostWalk_MilestoneAchievement_StaleNeighborInsideCoalesceWindow_DoesNotInflateLiveExpected()
        {
            var liveMilestone = new GameStateEvent
            {
                ut = 50.05,
                eventType = GameStateEventType.MilestoneAchieved,
                key = "LaterMilestone"
            };
            GameStateStore.AddEvent(ref liveMilestone);
            var liveFunds = MakeKeyedFundsChanged(50.05, 0, 800, "Progression");
            GameStateStore.AddEvent(ref liveFunds);

            var staleAction = new GameAction
            {
                UT = 50.00,
                Type = GameActionType.MilestoneAchievement,
                MilestoneId = "FirstLaunch",
                Effective = true,
                MilestoneFundsAwarded = 800f
            };
            var liveAction = new GameAction
            {
                UT = 50.05,
                Type = GameActionType.MilestoneAchievement,
                MilestoneId = "LaterMilestone",
                Effective = true,
                MilestoneFundsAwarded = 800f
            };

            LedgerOrchestrator.ReconcilePostWalk(
                GameStateStore.Events,
                new List<GameAction> { staleAction, liveAction },
                utCutoff: null);

            Assert.DoesNotContain(logLines, l =>
                l.Contains("Earnings reconciliation (post-walk, funds)") &&
                l.Contains("LaterMilestone"));
        }

        [Fact]
        public void PostWalk_MilestoneAchievement_StaleObservedEventIgnored_InLiveWindow()
        {
            RecordingStore.AddCommittedInternal(new Recording
            {
                RecordingId = "live-rec",
                VesselName = "Visible"
            });

            var staleFunds = MakeKeyedFundsChanged(50.05, 0, 800, "Progression");
            staleFunds.recordingId = "old-rec";
            var liveMilestone = new GameStateEvent
            {
                ut = 50.05,
                eventType = GameStateEventType.MilestoneAchieved,
                key = "LaterMilestone",
                recordingId = "live-rec"
            };
            var liveFunds = MakeKeyedFundsChanged(50.05, 0, 800, "Progression");
            liveFunds.recordingId = "live-rec";

            var action = new GameAction
            {
                UT = 50.05,
                Type = GameActionType.MilestoneAchievement,
                MilestoneId = "LaterMilestone",
                Effective = true,
                MilestoneFundsAwarded = 800f
            };

            LedgerOrchestrator.ReconcilePostWalk(
                new List<GameStateEvent> { staleFunds, liveMilestone, liveFunds },
                new List<GameAction> { action },
                utCutoff: null);

            Assert.DoesNotContain(logLines, l =>
                l.Contains("Earnings reconciliation (post-walk, funds)") &&
                l.Contains("LaterMilestone"));
        }

        [Fact]
        public void PostWalk_MilestoneAchievement_ThresholdStraddlingStaleNeighbor_DoesNotSuppressLiveFallback()
        {
            MilestoneStore.AddMilestoneForTesting(new Milestone
            {
                MilestoneId = "m1",
                StartUT = 0,
                EndUT = 50.0,
                Committed = true,
                Events = new List<GameStateEvent>
                {
                    new GameStateEvent
                    {
                        ut = 50.0,
                        eventType = GameStateEventType.TechResearched,
                        key = "m1-seed"
                    }
                }
            });

            var liveFunds = MakeKeyedFundsChanged(50.05, 0, 800, "Progression");
            GameStateStore.AddEvent(ref liveFunds);

            var staleAction = new GameAction
            {
                UT = 49.98,
                Type = GameActionType.MilestoneAchievement,
                MilestoneId = "FirstLaunch",
                Effective = true,
                MilestoneFundsAwarded = 800f
            };
            var liveAction = new GameAction
            {
                UT = 50.05,
                Type = GameActionType.MilestoneAchievement,
                MilestoneId = "LaterMilestone",
                Effective = true,
                MilestoneFundsAwarded = 800f
            };

            LedgerOrchestrator.ReconcilePostWalk(
                GameStateStore.Events,
                new List<GameAction> { staleAction, liveAction },
                utCutoff: null);

            Assert.DoesNotContain(logLines, l =>
                l.Contains("Earnings reconciliation (post-walk, funds)") &&
                l.Contains("LaterMilestone"));
            Assert.Contains(logLines, l => l.Contains("Post-walk reconcile: actions=1"));
        }

        [Fact]
        public void PostWalk_MilestoneAchievement_LiveNoSourceOverlap_SkipsAmbiguousFallback()
        {
            var liveFunds = MakeKeyedFundsChanged(50.05, 0, 800, "Progression");
            GameStateStore.AddEvent(ref liveFunds);

            var firstAction = new GameAction
            {
                UT = 50.00,
                Type = GameActionType.MilestoneAchievement,
                MilestoneId = "FirstLaunch",
                Effective = true,
                MilestoneFundsAwarded = 800f
            };
            var secondAction = new GameAction
            {
                UT = 50.05,
                Type = GameActionType.MilestoneAchievement,
                MilestoneId = "LaterMilestone",
                Effective = true,
                MilestoneFundsAwarded = 800f
            };

            LedgerOrchestrator.ReconcilePostWalk(
                GameStateStore.Events,
                new List<GameAction> { firstAction, secondAction },
                utCutoff: null);

            Assert.DoesNotContain(logLines, l => l.Contains("Earnings reconciliation (post-walk,"));
            Assert.Contains(logLines, l => l.Contains("Post-walk reconcile: actions=0"));
        }

        // ---------- ReputationEarning / ReputationPenalty ----------

        [Fact]
        public void PostWalk_ReputationEarning_CurveMatch_NoWarn()
        {
            // ReputationSource enum today has ContractComplete / Milestone / Other.
            // RepSource.Other is synthetic -> ClassifyPostWalk returns Reconcile=false.
            // Use ContractComplete so the test exercises the ContractReward key path.
            var events = new List<GameStateEvent>
            {
                MakeKeyedRepChanged(700, 10, 17, "ContractReward")           // +7
            };
            var action = new GameAction
            {
                UT = 700,
                Type = GameActionType.ReputationEarning,
                NominalRep = 10f,
                RepSource = ReputationSource.ContractComplete,
                EffectiveRep = 7f
            };
            var actions = new List<GameAction> { action };

            LedgerOrchestrator.ReconcilePostWalk(events, actions, utCutoff: null);

            Assert.DoesNotContain(logLines, l => l.Contains("Earnings reconciliation (post-walk, rep)"));
        }

        [Fact]
        public void PostWalk_ReputationEarning_CurveDiverges_Warn()
        {
            var events = new List<GameStateEvent>
            {
                // Observed +12 from KSP, but walk's curve output was +7 -> 5 rep mismatch
                MakeKeyedRepChanged(700, 10, 22, "ContractReward")           // +12
            };
            var action = new GameAction
            {
                UT = 700,
                Type = GameActionType.ReputationEarning,
                NominalRep = 10f,
                RepSource = ReputationSource.ContractComplete,
                EffectiveRep = 7f     // diverges from observed +12
            };
            var actions = new List<GameAction> { action };

            LedgerOrchestrator.ReconcilePostWalk(events, actions, utCutoff: null);

            Assert.Contains(logLines, l =>
                l.Contains("Earnings reconciliation (post-walk, rep)") &&
                l.Contains("ReputationEarning"));
        }

        [Fact]
        public void PostWalk_ReputationPenalty_CurveMatch_NoWarn()
        {
            var events = new List<GameStateEvent>
            {
                MakeKeyedRepChanged(900, 20, 17, "ContractPenalty")          // -3
            };
            var action = new GameAction
            {
                UT = 900,
                Type = GameActionType.ReputationPenalty,
                NominalPenalty = 5f,
                RepPenaltySource = ReputationPenaltySource.ContractFail,
                EffectiveRep = -3f
            };
            var actions = new List<GameAction> { action };

            LedgerOrchestrator.ReconcilePostWalk(events, actions, utCutoff: null);

            Assert.DoesNotContain(logLines, l => l.Contains("Earnings reconciliation (post-walk,"));
        }

        // ---------- KSC-path FundsEarning / ScienceEarning ----------

        [Fact]
        public void PostWalk_FundsEarning_KscPath_Match_NoWarn()
        {
            var events = new List<GameStateEvent>
            {
                // Keyed "Other" to represent a generic KSC-path funds earning whose
                // emitter did not attach a strategy/recovery/contract reason.
                MakeKeyedFundsChanged(1100, 20000, 21000, "Other")
            };
            var action = new GameAction
            {
                UT = 1100,
                Type = GameActionType.FundsEarning,
                FundsSource = FundsEarningSource.Other,
                Effective = true,
                FundsAwarded = 1000f
            };
            var actions = new List<GameAction> { action };

            LedgerOrchestrator.ReconcilePostWalk(events, actions, utCutoff: null);

            Assert.DoesNotContain(logLines, l => l.Contains("Earnings reconciliation (post-walk, funds)"));
        }

        [Fact]
        public void PostWalk_ScienceEarning_SubjectCapApplied_Match_NoWarn()
        {
            // ScienceEarning with EffectiveScience already post-cap. Observed matches.
            var events = new List<GameStateEvent>
            {
                MakeKeyedScienceChanged(1200, 0, 8.5, "ScienceTransmission")
            };
            var action = new GameAction
            {
                UT = 1200,
                Type = GameActionType.ScienceEarning,
                SubjectId = "crewReport@KerbinSrfLanded",
                Effective = true,
                ScienceAwarded = 10f,            // raw pre-cap
                EffectiveScience = 8.5f          // post-cap
            };
            var actions = new List<GameAction> { action };

            LedgerOrchestrator.ReconcilePostWalk(events, actions, utCutoff: null);

            Assert.DoesNotContain(logLines, l => l.Contains("Earnings reconciliation (post-walk, sci)"));
        }

        [Fact]
        public void PostWalk_ScienceEarning_EndAnchoredCommit_MatchesEarlierTransmissionWindow_NoWarn()
        {
            // #468: the committed ScienceEarning stays anchored at recording end/recovery
            // UT, but the paired ScienceTransmission events were emitted earlier in flight.
            var events = new List<GameStateEvent>
            {
                MakeKeyedScienceChanged(39.8, 0.0, 5.5, "ScienceTransmission", recordingId: "rec_sci_window"),
                MakeKeyedScienceChanged(66.3, 5.5, 11.0, "ScienceTransmission", recordingId: "rec_sci_window")
            };
            var action = new GameAction
            {
                UT = 204.4,
                Type = GameActionType.ScienceEarning,
                RecordingId = "rec_sci_window",
                SubjectId = "mysteryGoo@KerbinSrfLandedLaunchPad",
                Effective = true,
                ScienceAwarded = 11.0f,
                EffectiveScience = 11.0f,
                StartUT = 10.0f,
                EndUT = 204.4f
            };
            var actions = new List<GameAction> { action };

            LedgerOrchestrator.ReconcilePostWalk(events, actions, utCutoff: null);

            Assert.DoesNotContain(logLines, l => l.Contains("Earnings reconciliation (post-walk, sci)"));
        }

        [Fact]
        public void PostWalk_ScienceEarning_EndAnchoredCommit_LargeUtFloatSpanStillMatchesEarlierTransmissionWindow_NoWarn()
        {
            // Reviewer follow-up: ScienceEarning spans round-trip through float fields.
            // At large UTs, the stored EndUT drifts from the double-backed action.UT by
            // more than 0.1s, so both the end-anchor gate and the widened window
            // boundaries must allow float quantization loss.
            const double actionUt = 10000000.4;

            var events = new List<GameStateEvent>
            {
                MakeKeyedScienceChanged(9999950.0, 0.0, 5.5, "ScienceTransmission", recordingId: "rec_sci_window_large_ut"),
                MakeKeyedScienceChanged(10000000.35, 5.5, 11.0, "ScienceTransmission", recordingId: "rec_sci_window_large_ut")
            };
            var action = new GameAction
            {
                UT = actionUt,
                Type = GameActionType.ScienceEarning,
                RecordingId = "rec_sci_window_large_ut",
                SubjectId = "mysteryGoo@KerbinSrfLandedLaunchPad",
                Effective = true,
                ScienceAwarded = 11.0f,
                EffectiveScience = 11.0f,
                StartUT = 9999900.0f,
                EndUT = (float)actionUt
            };
            Assert.NotEqual(actionUt, (double)action.EndUT);

            LedgerOrchestrator.ReconcilePostWalk(events, new List<GameAction> { action }, utCutoff: null);

            Assert.DoesNotContain(logLines, l => l.Contains("Earnings reconciliation (post-walk, sci)"));
        }

        [Fact]
        public void PostWalk_ScienceEarning_CollapsedLargeUtPersistedSpan_DoesNotFallbackToWholeRecording()
        {
            const double actionUt = 10000000.4;

            var rec = new Recording
            {
                RecordingId = "rec_sci_window_collapsed",
                VesselName = "Collapsed",
                ExplicitStartUT = 9999950.0,
                ExplicitEndUT = actionUt
            };
            RecordingStore.AddRecordingWithTreeForTesting(rec);

            var events = new List<GameStateEvent>
            {
                MakeKeyedScienceChanged(9999950.0, 0.0, 3.0, "ScienceTransmission", recordingId: "rec_sci_window_collapsed"),
                MakeKeyedScienceChanged(10000000.35, 3.0, 8.5, "ScienceTransmission", recordingId: "rec_sci_window_collapsed")
            };
            var action = new GameAction
            {
                UT = actionUt,
                Type = GameActionType.ScienceEarning,
                RecordingId = "rec_sci_window_collapsed",
                SubjectId = "mysteryGoo@KerbinSrfLandedLaunchPad",
                Effective = true,
                ScienceAwarded = 5.5f,
                EffectiveScience = 5.5f,
                StartUT = (float)10000000.35,
                EndUT = (float)actionUt
            };
            Assert.Equal(action.StartUT, action.EndUT);

            LedgerOrchestrator.ReconcilePostWalk(events, new List<GameAction> { action }, utCutoff: null);

            Assert.DoesNotContain(logLines, l => l.Contains("Earnings reconciliation (post-walk, sci)"));
            Assert.Contains(logLines, l =>
                l.Contains("Post-walk match: ScienceEarning sci") &&
                l.Contains("expected=5.5, observed=5.5"));
            Assert.DoesNotContain(logLines, l =>
                l.Contains("falling back to recording rec_sci_window_collapsed"));
            Assert.Contains(logLines, l =>
                l.Contains("collapsed persisted span") &&
                l.Contains("rec_sci_window_collapsed"));
        }

        [Fact]
        public void PostWalk_ScienceEarning_CollapsedLargeUtPersistedSpan_UsesReconstructedScopeForUntaggedPreRecordingEvent()
        {
            const double actionUt = 10000000.4;

            var events = new List<GameStateEvent>
            {
                MakeKeyedScienceChanged(10000000.35, 0.0, 2.5, "ScienceTransmission"),
                MakeKeyedScienceChanged(10000000.38, 2.5, 5.5, "ScienceTransmission", recordingId: "rec_sci_window_collapsed_untagged")
            };
            var action = new GameAction
            {
                UT = actionUt,
                Type = GameActionType.ScienceEarning,
                RecordingId = "rec_sci_window_collapsed_untagged",
                SubjectId = "mysteryGoo@KerbinSrfLandedLaunchPad",
                Effective = true,
                ScienceAwarded = 5.5f,
                EffectiveScience = 5.5f,
                Method = ScienceMethod.Transmitted,
                StartUT = (float)10000000.35,
                EndUT = (float)actionUt
            };
            Assert.Equal(action.StartUT, action.EndUT);

            LedgerOrchestrator.ReconcilePostWalk(events, new List<GameAction> { action }, utCutoff: null);

            Assert.DoesNotContain(logLines, l => l.Contains("Earnings reconciliation (post-walk, sci)"));
            Assert.Contains(logLines, l =>
                l.Contains("Post-walk match: ScienceEarning sci") &&
                l.Contains("expected=5.5, observed=5.5"));
        }

        [Theory]
        [InlineData(true, 0.0)]
        [InlineData(false, 199309719.53)] // a row from before the key, its flight ended 5.7 s later
        [InlineData(false, 0.0)] // no recording to ask
        public void PostWalk_ScienceEarning_CaptureDatedRowsAtLateCareerUt_SecondsApart_KeepPlainWindows(
            bool captureDated, double recordingEndUt)
        {
            // POSTWALK-SCIENCE-WINDOW-FLOAT-SPAN, the owner's Moho 2 career: at UT 1.99e8 one
            // float step is 16 s, so two capture-dated rows 7 s apart both store a collapsed
            // span. Read as end-anchored, the later row's window widened back over the earlier
            // transmission (expected=65.7, observed=94.9 across 2 events). A capture-dated row
            // keeps the plain window at its UT. A row from before the key is told apart by its
            // recording: its UT is not the recording's end. With no recording to ask, the
            // unflagged row keeps the legacy reading.
            const double temperatureUt = 199309706.8;
            const double seismicUt = 199309713.8;
            const string recId = "rec_moho_late_career";
            if (recordingEndUt > 0.0)
            {
                RecordingStore.AddRecordingWithTreeForTesting(new Recording
                {
                    RecordingId = recId,
                    VesselName = "Moho 2",
                    ExplicitStartUT = 199300000.0,
                    ExplicitEndUT = recordingEndUt
                });
            }

            var events = new List<GameStateEvent>
            {
                MakeKeyedScienceChanged(temperatureUt, 1000.0, 1029.2, "ScienceTransmission", recordingId: recId),
                MakeKeyedScienceChanged(seismicUt, 1029.2, 1094.9, "ScienceTransmission", recordingId: recId)
            };
            var temperature = new GameAction
            {
                UT = temperatureUt,
                Type = GameActionType.ScienceEarning,
                RecordingId = recId,
                SubjectId = "temperatureScan@MohoSrfLandedWesternLowlands",
                Effective = true,
                ScienceAwarded = 29.2f,
                EffectiveScience = 29.2f,
                Method = ScienceMethod.Transmitted,
                StartUT = (float)temperatureUt,
                EndUT = (float)temperatureUt,
                ScienceCaptureDated = captureDated
            };
            var seismic = new GameAction
            {
                UT = seismicUt,
                Type = GameActionType.ScienceEarning,
                RecordingId = recId,
                SubjectId = "seismicScan@MohoSrfLandedWesternLowlands",
                Effective = true,
                ScienceAwarded = 65.7f,
                EffectiveScience = 65.7f,
                Method = ScienceMethod.Transmitted,
                StartUT = (float)seismicUt,
                EndUT = (float)seismicUt,
                ScienceCaptureDated = captureDated
            };
            Assert.Equal(seismic.StartUT, temperature.EndUT);

            LedgerOrchestrator.ReconcilePostWalk(
                events, new List<GameAction> { temperature, seismic }, utCutoff: null);

            if (captureDated || recordingEndUt > 0.0)
            {
                Assert.DoesNotContain(logLines, l => l.Contains("Earnings reconciliation (post-walk, sci)"));
                Assert.Contains(logLines, l =>
                    l.Contains("Post-walk match: ScienceEarning sci") &&
                    l.Contains("expected=65.7, observed=65.7"));
                Assert.Contains(logLines, l =>
                    l.Contains("Post-walk science window:") &&
                    l.Contains("capture-dated") &&
                    l.Contains(recId));
            }
            else
            {
                Assert.Contains(logLines, l =>
                    l.Contains("Earnings reconciliation (post-walk, sci)") &&
                    l.Contains("expected=65.7, observed=94.9"));
            }
        }

        [Fact]
        public void PostWalk_ScienceEarning_EndDatedRowOfAShortFlight_KeepsItsSpanWindow()
        {
            // The mirror: a flight shorter than one float step also stores a collapsed span, but
            // its end-dated row lies at the recording's end, so its earlier capture still counts.
            const double endUt = 199309719.53;
            const string recId = "rec_short_late_career";
            RecordingStore.AddRecordingWithTreeForTesting(new Recording
            {
                RecordingId = recId, VesselName = "Hopper", ExplicitStartUT = endUt - 4.0, ExplicitEndUT = endUt
            });
            var row = new GameAction
            {
                UT = endUt,
                Type = GameActionType.ScienceEarning,
                RecordingId = recId,
                SubjectId = "temperatureScan@MohoSrfLandedWesternLowlands",
                Effective = true,
                ScienceAwarded = 29.2f,
                EffectiveScience = 29.2f,
                Method = ScienceMethod.Transmitted,
                StartUT = (float)(endUt - 4.0),
                EndUT = (float)endUt
            };
            Assert.Equal(row.StartUT, row.EndUT);

            LedgerOrchestrator.ReconcilePostWalk(
                new List<GameStateEvent>
                {
                    MakeKeyedScienceChanged(endUt - 3.0, 1000.0, 1029.2, "ScienceTransmission", recordingId: recId)
                },
                new List<GameAction> { row }, utCutoff: null);

            Assert.DoesNotContain(logLines, l => l.Contains("Earnings reconciliation (post-walk, sci)"));
        }

        [Fact]
        public void PostWalk_ScienceEarning_CaptureDatedKscRecoveryRow_MatchesItsUntaggedEvent()
        {
            // A KSC recovery subject converts with startUT == endUT == its capture UT and a
            // real recording id, and stock's VesselRecovery ScienceChanged event is untagged.
            // The capture-dated plain window applies to the observed side only: the scope
            // check of the untagged event still reads a window that contains the row's UT,
            // not the one-point float span (which misses a UT a float cannot hold exactly).
            const double captureUt = 250.123456789;
            const string recId = "rec_ksc_recovered";
            Assert.NotEqual(captureUt, (double)(float)captureUt);

            var events = new List<GameStateEvent>
            {
                MakeKeyedScienceChanged(captureUt, 100.0, 101.2, "VesselRecovery", recordingId: "")
            };
            var action = new GameAction
            {
                UT = captureUt,
                Type = GameActionType.ScienceEarning,
                RecordingId = recId,
                SubjectId = "crewReport@KerbinSrfLandedLaunchPad",
                Effective = true,
                ScienceAwarded = 1.2f,
                EffectiveScience = 1.2f,
                Method = ScienceMethod.Recovered,
                StartUT = (float)captureUt,
                EndUT = (float)captureUt,
                ScienceCaptureDated = true
            };
            EnsureVisibleRecording(recId);

            LedgerOrchestrator.ReconcilePostWalk(events, new List<GameAction> { action }, utCutoff: null);

            Assert.DoesNotContain(logLines, l => l.Contains("Earnings reconciliation (post-walk, sci)"));
            Assert.Contains(logLines, l =>
                l.Contains("Post-walk match: ScienceEarning sci") &&
                l.Contains("expected=1.2, observed=1.2"));
        }

        [Fact]
        public void PostWalk_ScienceEarning_AndMilestoneAchievement_SameUtNeighborhood_DoNotCrossCoalesce()
        {
            var events = new List<GameStateEvent>
            {
                MakeKeyedScienceChanged(39.8, 0.0, 5.5, "ScienceTransmission", recordingId: "rec_mix"),
                MakeKeyedScienceChanged(66.3, 5.5, 11.0, "ScienceTransmission", recordingId: "rec_mix"),
                MakeKeyedScienceChanged(204.45, 11.0, 14.0, "Progression", recordingId: "rec_mix")
            };
            var actions = new List<GameAction>
            {
                new GameAction
                {
                    UT = 204.4,
                    Type = GameActionType.ScienceEarning,
                    RecordingId = "rec_mix",
                    SubjectId = "mysteryGoo@KerbinSrfLandedLaunchPad",
                    Effective = true,
                    ScienceAwarded = 11.0f,
                    EffectiveScience = 11.0f,
                    StartUT = 10.0f,
                    EndUT = 204.4f
                },
                new GameAction
                {
                    UT = 204.45,
                    Type = GameActionType.MilestoneAchievement,
                    RecordingId = "rec_mix",
                    MilestoneId = "Kerbin/Escape",
                    Effective = true,
                    MilestoneScienceAwarded = 3.0f
                }
            };

            LedgerOrchestrator.ReconcilePostWalk(events, actions, utCutoff: null);

            Assert.DoesNotContain(logLines, l => l.Contains("Earnings reconciliation (post-walk, sci)"));

            var scienceMatches = logLines.FindAll(l =>
                l.Contains("Post-walk match: ScienceEarning sci"));
            var milestoneMatches = logLines.FindAll(l =>
                l.Contains("Post-walk match: MilestoneAchievement sci"));

            Assert.Single(scienceMatches);
            Assert.Single(milestoneMatches);
            Assert.Contains("within science window [10.0,204.4]", scienceMatches[0]);
            Assert.Contains("id=mysteryGoo@KerbinSrfLandedLaunchPad", scienceMatches[0]);
            Assert.Contains("within 0.1s of ut=204.5", milestoneMatches[0]);
            Assert.Contains("id=Kerbin/Escape", milestoneMatches[0]);
        }

        [Fact]
        public void PostWalk_ScienceEarning_EndAnchoredCommit_MultiSubjectRecording_CoalescesOnce()
        {
            var events = new List<GameStateEvent>
            {
                MakeKeyedScienceChanged(39.8, 0.0, 5.5, "ScienceTransmission", recordingId: "rec_multi_subject"),
                MakeKeyedScienceChanged(66.3, 5.5, 11.0, "ScienceTransmission", recordingId: "rec_multi_subject"),
                MakeKeyedScienceChanged(80.0, 11.0, 15.0, "ScienceTransmission", recordingId: "rec_multi_subject")
            };
            var actions = new List<GameAction>
            {
                new GameAction
                {
                    UT = 204.4,
                    Type = GameActionType.ScienceEarning,
                    RecordingId = "rec_multi_subject",
                    SubjectId = "mysteryGoo@KerbinSrfLandedLaunchPad",
                    Effective = true,
                    ScienceAwarded = 11.0f,
                    EffectiveScience = 11.0f,
                    StartUT = 10.0f,
                    EndUT = 204.4f
                },
                new GameAction
                {
                    UT = 204.4,
                    Type = GameActionType.ScienceEarning,
                    RecordingId = "rec_multi_subject",
                    SubjectId = "crewReport@KerbinSrfLandedLaunchPad",
                    Effective = true,
                    ScienceAwarded = 4.0f,
                    EffectiveScience = 4.0f,
                    StartUT = 10.0f,
                    EndUT = 204.4f
                }
            };

            LedgerOrchestrator.ReconcilePostWalk(events, actions, utCutoff: null);

            Assert.DoesNotContain(logLines, l => l.Contains("Earnings reconciliation (post-walk, sci)"));

            var scienceMatches = logLines.FindAll(l =>
                l.Contains("Post-walk match: ScienceEarning sci"));

            Assert.Single(scienceMatches);
            Assert.Contains(
                "ids=[mysteryGoo@KerbinSrfLandedLaunchPad, crewReport@KerbinSrfLandedLaunchPad] across 2 action(s)",
                scienceMatches[0]);
            Assert.Contains("expected=15.0, observed=15.0", scienceMatches[0]);
            Assert.Contains("within science window [10.0,204.4]", scienceMatches[0]);
        }

        [Fact]
        public void PostWalk_ScienceEarning_PreRecordingUntaggedAndRecoveredEvents_Match_NoWarn()
        {
            var events = new List<GameStateEvent>
            {
                MakeKeyedScienceChanged(88.7, 0.0, 1.5, "ScienceTransmission"),
                MakeKeyedScienceChanged(94.6, 1.5, 2.7, "VesselRecovery"),
                MakeKeyedScienceChanged(116.2, 2.7, 6.2, "ScienceTransmission", recordingId: "rec_launchpad_prologue"),
                MakeKeyedScienceChanged(117.8, 6.2, 7.6, "VesselRecovery", recordingId: "rec_launchpad_prologue")
            };
            var actions = new List<GameAction>
            {
                new GameAction
                {
                    UT = 248.8,
                    Type = GameActionType.ScienceEarning,
                    RecordingId = "rec_launchpad_prologue",
                    SubjectId = "mysteryGoo@KerbinSrfLandedLaunchPad",
                    Effective = true,
                    ScienceAwarded = 1.5f,
                    EffectiveScience = 1.5f,
                    Method = ScienceMethod.Transmitted,
                    StartUT = 88.7f,
                    EndUT = 248.8f
                },
                new GameAction
                {
                    UT = 248.8,
                    Type = GameActionType.ScienceEarning,
                    RecordingId = "rec_launchpad_prologue",
                    SubjectId = "temperatureScan@KerbinSrfLandedLaunchPad",
                    Effective = true,
                    ScienceAwarded = 1.2f,
                    EffectiveScience = 1.2f,
                    Method = ScienceMethod.Recovered,
                    StartUT = 94.6f,
                    EndUT = 248.8f
                },
                new GameAction
                {
                    UT = 248.8,
                    Type = GameActionType.ScienceEarning,
                    RecordingId = "rec_launchpad_prologue",
                    SubjectId = "mysteryGoo@KerbinFlyingLow",
                    Effective = true,
                    ScienceAwarded = 3.5f,
                    EffectiveScience = 3.5f,
                    Method = ScienceMethod.Transmitted,
                    StartUT = 116.2f,
                    EndUT = 248.8f
                },
                new GameAction
                {
                    UT = 248.8,
                    Type = GameActionType.ScienceEarning,
                    RecordingId = "rec_launchpad_prologue",
                    SubjectId = "telemetryReport@KerbinFlyingLow",
                    Effective = true,
                    ScienceAwarded = 1.4f,
                    EffectiveScience = 1.4f,
                    Method = ScienceMethod.Recovered,
                    StartUT = 117.8f,
                    EndUT = 248.8f
                }
            };

            LedgerOrchestrator.ReconcilePostWalk(events, actions, utCutoff: null);

            Assert.DoesNotContain(logLines, l => l.Contains("Earnings reconciliation (post-walk, sci)"));

            var scienceMatches = logLines.FindAll(l =>
                l.Contains("Post-walk match: ScienceEarning sci"));
            Assert.Equal(2, scienceMatches.Count);
            Assert.Contains(scienceMatches, l =>
                l.Contains("expected=5.0, observed=5.0") &&
                l.Contains("keyed 'ScienceTransmission'") &&
                l.Contains("within science window [88.7,248.8]"));
            Assert.Contains(scienceMatches, l =>
                l.Contains("expected=2.6, observed=2.6") &&
                l.Contains("keyed 'VesselRecovery'") &&
                l.Contains("within science window [94.6,248.8]"));
        }

        [Fact]
        public void PostWalk_ScienceEarning_RepeatedNonConvergingWindow_WarnsOnce()
        {
            var actions = new List<GameAction>
            {
                new GameAction
                {
                    UT = 248.8,
                    Type = GameActionType.ScienceEarning,
                    RecordingId = "rec_warn_once",
                    SubjectId = "mysteryGoo@KerbinFlyingLow",
                    Effective = true,
                    ScienceAwarded = 3.5f,
                    EffectiveScience = 3.5f,
                    Method = ScienceMethod.Transmitted,
                    StartUT = 116.2f,
                    EndUT = 248.8f
                }
            };

            LedgerOrchestrator.ReconcilePostWalk(new List<GameStateEvent>(), actions, utCutoff: null);
            LedgerOrchestrator.ReconcilePostWalk(new List<GameStateEvent>(), actions, utCutoff: null);

            Assert.Single(logLines.FindAll(l =>
                l.Contains("Earnings reconciliation (post-walk, sci)") &&
                l.Contains("mysteryGoo@KerbinFlyingLow")));
        }

        [Fact]
        public void Reconcile_ScienceWindow_IncludesPreRecordingUntaggedScienceEvents_NoWarn()
        {
            var events = new List<GameStateEvent>
            {
                MakeKeyedScienceChanged(88.7, 0.0, 1.5, "ScienceTransmission"),
                MakeKeyedScienceChanged(89.0, 1.5, 2.1, "ScienceTransmission"),
                MakeKeyedScienceChanged(94.6, 2.1, 3.3, "VesselRecovery"),
                MakeKeyedScienceChanged(108.8, 3.3, 6.1, "VesselRecovery", recordingId: "rec_commit_science"),
                MakeKeyedScienceChanged(116.2, 6.1, 9.6, "ScienceTransmission", recordingId: "rec_commit_science"),
                MakeKeyedScienceChanged(117.8, 9.6, 11.0, "VesselRecovery", recordingId: "rec_commit_science")
            };
            var newActions = new List<GameAction>
            {
                new GameAction
                {
                    UT = 248.8,
                    Type = GameActionType.ScienceEarning,
                    RecordingId = "rec_commit_science",
                    SubjectId = "mysteryGoo@KerbinSrfLandedLaunchPad",
                    Effective = true,
                    ScienceAwarded = 1.5f,
                    EffectiveScience = 1.5f,
                    Method = ScienceMethod.Transmitted,
                    StartUT = 88.7f,
                    EndUT = 248.8f
                },
                new GameAction
                {
                    UT = 248.8,
                    Type = GameActionType.ScienceEarning,
                    RecordingId = "rec_commit_science",
                    SubjectId = "telemetryReport@KerbinSrfLandedLaunchPad",
                    Effective = true,
                    ScienceAwarded = 0.6f,
                    EffectiveScience = 0.6f,
                    Method = ScienceMethod.Transmitted,
                    StartUT = 89.0f,
                    EndUT = 248.8f
                },
                new GameAction
                {
                    UT = 248.8,
                    Type = GameActionType.ScienceEarning,
                    RecordingId = "rec_commit_science",
                    SubjectId = "temperatureScan@KerbinSrfLandedLaunchPad",
                    Effective = true,
                    ScienceAwarded = 1.2f,
                    EffectiveScience = 1.2f,
                    Method = ScienceMethod.Recovered,
                    StartUT = 94.6f,
                    EndUT = 248.8f
                },
                new GameAction
                {
                    UT = 248.8,
                    Type = GameActionType.ScienceEarning,
                    RecordingId = "rec_commit_science",
                    SubjectId = "temperatureScan@KerbinFlyingLowShores",
                    Effective = true,
                    ScienceAwarded = 2.8f,
                    EffectiveScience = 2.8f,
                    Method = ScienceMethod.Recovered,
                    StartUT = 108.8f,
                    EndUT = 248.8f
                },
                new GameAction
                {
                    UT = 248.8,
                    Type = GameActionType.ScienceEarning,
                    RecordingId = "rec_commit_science",
                    SubjectId = "mysteryGoo@KerbinFlyingLow",
                    Effective = true,
                    ScienceAwarded = 3.5f,
                    EffectiveScience = 3.5f,
                    Method = ScienceMethod.Transmitted,
                    StartUT = 116.2f,
                    EndUT = 248.8f
                },
                new GameAction
                {
                    UT = 248.8,
                    Type = GameActionType.ScienceEarning,
                    RecordingId = "rec_commit_science",
                    SubjectId = "telemetryReport@KerbinFlyingLow",
                    Effective = true,
                    ScienceAwarded = 1.4f,
                    EffectiveScience = 1.4f,
                    Method = ScienceMethod.Recovered,
                    StartUT = 117.8f,
                    EndUT = 248.8f
                }
            };

            LedgerOrchestrator.ReconcileEarningsWindow(
                events,
                newActions,
                startUT: 100.3,
                endUT: 248.8,
                recordingId: "rec_commit_science");

            Assert.DoesNotContain(logLines, l => l.Contains("Earnings reconciliation (sci)"));
        }

        // A flight that goes on from a committed recording commits it again: the science
        // events are still in the store, the rows already in the ledger.
        private static GameAction FiledTransmission(double ut, float science, string recordingId)
        {
            return new GameAction
            {
                UT = ut,
                Type = GameActionType.ScienceEarning,
                RecordingId = recordingId,
                SubjectId = "crewReport@DunaInSpaceHigh" + ut.ToString("F0", CultureInfo.InvariantCulture),
                Effective = true,
                ScienceAwarded = science,
                EffectiveScience = science,
                Method = ScienceMethod.Transmitted,
                StartUT = 100f,
                EndUT = 900f
            };
        }

        private static List<GameStateEvent> TwoTransmissions(string recordingId)
        {
            return new List<GameStateEvent>
            {
                MakeKeyedScienceChanged(200, 100, 132.9, "ScienceTransmission", recordingId),
                MakeKeyedScienceChanged(300, 132.9, 154.8, "ScienceTransmission", recordingId)
            };
        }

        [Fact]
        public void Reconcile_SecondCommit_ScienceRowsAlreadyInTheLedger_NoWarn()
        {
            var events = TwoTransmissions("rec-duna");
            Ledger.AddAction(FiledTransmission(200, 32.9f, "rec-duna"));
            Ledger.AddAction(FiledTransmission(300, 21.9f, "rec-duna"));

            LedgerOrchestrator.ReconcileEarningsWindow(
                events, new List<GameAction>(), 100, 900, "rec-duna");

            Assert.DoesNotContain(logLines, l => l.Contains("Earnings reconciliation (sci)"));
            Assert.Contains(logLines, l => l.Contains("counted 2 science row(s) totalling 54.8")
                && l.Contains("rec-duna"));
        }

        [Fact]
        public void Reconcile_SecondCommit_OneRecoveryEventPaysSeveralFiledRows_NoWarn()
        {
            var events = new List<GameStateEvent>
            {
                MakeKeyedScienceChanged(800, 10, 18, "VesselRecovery", "rec-duna")
            };
            GameAction first = FiledTransmission(800, 5f, "rec-duna");
            GameAction second = FiledTransmission(800, 3f, "rec-duna");
            first.Method = second.Method = ScienceMethod.Recovered;
            second.SubjectId = "mysteryGoo@DunaSrfLanded";
            Ledger.AddAction(first);
            Ledger.AddAction(second);

            LedgerOrchestrator.ReconcileEarningsWindow(
                events, new List<GameAction>(), 100, 900, "rec-duna");

            Assert.DoesNotContain(logLines, l => l.Contains("Earnings reconciliation (sci)"));
        }

        // The real mismatches a second commit must still report: an event with no row, a row
        // of another recording, a row that credits another amount, a row of another reason.
        [Theory]
        [InlineData("no-row")]
        [InlineData("other-recording")]
        [InlineData("other-amount")]
        [InlineData("other-reason")]
        [InlineData("other-moment")]
        public void Reconcile_SecondCommit_ARealScienceMismatchStillWarns(string kind)
        {
            var events = TwoTransmissions("rec-duna");
            Ledger.AddAction(FiledTransmission(200, 32.9f, "rec-duna"));
            GameAction second = FiledTransmission(300, 21.9f, "rec-duna");
            switch (kind)
            {
                case "other-recording": second.RecordingId = "rec-other"; break;
                case "other-amount": second.EffectiveScience = 5f; break;
                case "other-reason": second.Method = ScienceMethod.Recovered; break;
                case "other-moment": second.UT = 350; break;
            }
            if (kind != "no-row") Ledger.AddAction(second);

            LedgerOrchestrator.ReconcileEarningsWindow(
                events, new List<GameAction>(), 100, 900, "rec-duna");

            Assert.Contains(logLines, l => l.Contains("Earnings reconciliation (sci)"));
        }

        [Fact]
        public void Reconcile_FirstCommit_ItsOwnRowInTheLedgerIsCountedOnce()
        {
            var events = TwoTransmissions("rec-duna");
            var rows = new List<GameAction>
            {
                FiledTransmission(200, 32.9f, "rec-duna"),
                FiledTransmission(300, 21.9f, "rec-duna")
            };
            Ledger.AddActions(rows);

            LedgerOrchestrator.ReconcileEarningsWindow(events, rows, 100, 900, "rec-duna");

            Assert.DoesNotContain(logLines, l => l.Contains("Earnings reconciliation (sci)"));
            Assert.DoesNotContain(logLines, l => l.Contains("that an earlier commit"));
        }

        [Fact]
        public void Reconcile_ScienceWindow_CollapsedLargeUtPersistedSpan_UsesReconstructedWindowForCommitMatch()
        {
            const double actionUt = 10000000.4;

            var events = new List<GameStateEvent>
            {
                MakeKeyedScienceChanged(10000000.35, 0.0, 2.5, "ScienceTransmission"),
                MakeKeyedScienceChanged(10000000.38, 2.5, 5.5, "ScienceTransmission", recordingId: "rec_commit_collapsed")
            };
            var action = new GameAction
            {
                UT = actionUt,
                Type = GameActionType.ScienceEarning,
                RecordingId = "rec_commit_collapsed",
                SubjectId = "mysteryGoo@KerbinSrfLandedLaunchPad",
                Effective = true,
                ScienceAwarded = 5.5f,
                EffectiveScience = 5.5f,
                Method = ScienceMethod.Transmitted,
                StartUT = (float)10000000.35,
                EndUT = (float)actionUt
            };
            Assert.Equal(action.StartUT, action.EndUT);

            LedgerOrchestrator.ReconcileEarningsWindow(
                events,
                new List<GameAction> { action },
                startUT: 10000000.36,
                endUT: actionUt,
                recordingId: "rec_commit_collapsed");

            Assert.DoesNotContain(logLines, l => l.Contains("Earnings reconciliation (sci)"));
            Assert.Contains(logLines, l =>
                l.Contains("extended science delta with 1") &&
                l.Contains("including 1 untagged pre-recording event(s)") &&
                l.Contains("rec_commit_collapsed"));
        }

        [Fact]
        public void Reconcile_ScienceWindow_StillWarnsForUnmatchedTaggedInWindowScience()
        {
            var events = new List<GameStateEvent>
            {
                MakeKeyedScienceChanged(120.0, 0.0, 5.0, "ScienceTransmission", recordingId: "rec_commit_gap"),
                MakeKeyedScienceChanged(130.0, 5.0, 6.0, "VesselRecovery", recordingId: "rec_commit_gap")
            };
            var newActions = new List<GameAction>
            {
                new GameAction
                {
                    UT = 248.8,
                    Type = GameActionType.ScienceEarning,
                    RecordingId = "rec_commit_gap",
                    SubjectId = "mysteryGoo@KerbinFlyingLow",
                    Effective = true,
                    ScienceAwarded = 5.0f,
                    EffectiveScience = 5.0f,
                    Method = ScienceMethod.Transmitted,
                    StartUT = 120.0f,
                    EndUT = 248.8f
                }
            };

            LedgerOrchestrator.ReconcileEarningsWindow(
                events,
                newActions,
                startUT: 100.3,
                endUT: 248.8,
                recordingId: "rec_commit_gap");

            Assert.Contains(logLines, l =>
                l.Contains("Earnings reconciliation (sci)") &&
                l.Contains("store delta=6.0") &&
                l.Contains("ledger emitted delta=5.0"));
        }

        // ---------- utCutoff ----------

        [Fact]
        public void PostWalk_UtCutoff_FiltersFutureActions_NoWarn()
        {
            // A ContractComplete at UT=500 with a funds-leg divergence. With utCutoff=200,
            // the action is filtered out and NO WARN fires (matches walk behavior).
            var events = new List<GameStateEvent>
            {
                MakeKeyedFundsChanged(500, 20000, 24700, "ContractReward")
            };
            var action = new GameAction
            {
                UT = 500,
                Type = GameActionType.ContractComplete,
                ContractId = "c_future",
                Effective = true,
                TransformedFundsReward = 9999f,   // gross divergence that WOULD warn
                EffectiveRep = 0f,
                TransformedScienceReward = 0f
            };
            var actions = new List<GameAction> { action };

            LedgerOrchestrator.ReconcilePostWalk(events, actions, utCutoff: 200.0);

            Assert.DoesNotContain(logLines, l => l.Contains("Earnings reconciliation (post-walk,"));
        }

        // ---------- No matching event ----------

        [Fact]
        public void PostWalk_NoMatchingEvent_WarnsMissingChannel()
        {
            var events = new List<GameStateEvent>
            {
                new GameStateEvent
                {
                    ut = 500,
                    eventType = GameStateEventType.ContractCompleted,
                    key = "c_orphan"
                }
            };
            var action = new GameAction
            {
                UT = 500,
                Type = GameActionType.ContractComplete,
                ContractId = "c_orphan",
                Effective = true,
                TransformedFundsReward = 4700f,
                EffectiveRep = 0f,
                TransformedScienceReward = 0f
            };
            var actions = new List<GameAction> { action };

            LedgerOrchestrator.ReconcilePostWalk(events, actions, utCutoff: null);

            Assert.Contains(logLines, l =>
                l.Contains("Earnings reconciliation (post-walk, funds)") &&
                l.Contains("ContractComplete") &&
                (l.Contains("no matching") || l.Contains("missing earning channel")));
        }

        [Fact]
        public void PostWalk_DoubleWarnGuard_TransformedActionOnlyFiresOnce()
        {
            // Regression guard for plan invariant I2 and success-criterion #6:
            // the existing per-action ReconcileKscAction path must NOT emit a
            // WARN for an action classified as Transformed, even when the
            // action genuinely diverges from the paired event. The post-walk
            // hook is the sole emitter of "Earnings reconciliation (post-walk,"
            // WARNs for the eight Transformed action types. If a future refactor
            // accidentally re-enables per-action WARN for a Transformed type,
            // this test catches the double-WARN regression.
            var events = new List<GameStateEvent>
            {
                MakeKeyedFundsChanged(500, 100000, 102000, "ContractReward"),
                MakeKeyedRepChanged(500, 10, 10, "ContractReward"),
                MakeKeyedScienceChanged(500, 0, 0, "ContractReward"),
            };
            var action = new GameAction
            {
                UT = 500,
                Type = GameActionType.ContractComplete,
                ContractId = "c_dbl",
                Effective = true,
                // Force a divergence: expected funds=+5000 but store saw +2000.
                TransformedFundsReward = 5000f,
                EffectiveRep = 0f,
                TransformedScienceReward = 0f,
            };
            var actions = new List<GameAction> { action };

            // Per-action KSC path (must stay silent on Transformed).
            Ledger.ResetForTesting();
            Ledger.AddAction(action);
            ReconcileKsc(events, new List<GameAction> { action }, action, action.UT);

            // Post-walk path (the only site allowed to WARN here).
            LedgerOrchestrator.ReconcilePostWalk(events, actions, utCutoff: null);

            // Post-walk must have emitted the mismatch WARN.
            Assert.Contains(logLines, l =>
                l.Contains("Earnings reconciliation (post-walk, funds)") &&
                l.Contains("ContractComplete"));

            // The KSC-path ReconcileKscAction must NOT have emitted a WARN for the same
            // action. Its WARNs are prefixed "KSC reconciliation (<channel>)", not
            // "Earnings reconciliation", so that prefix is what has to be absent.
            Assert.DoesNotContain(logLines, l => l.Contains("KSC reconciliation ("));
            Assert.DoesNotContain(logLines, l =>
                l.Contains("Earnings reconciliation") &&
                l.Contains("(funds)") &&
                !l.Contains("(post-walk"));

            // and the silent path is positively witnessed by its own VERBOSE skip line.
            Assert.Contains(logLines, l =>
                l.Contains("KSC reconciliation: ContractComplete skipped"));
        }

        #endregion

        [Fact]
        public void ReconcileKsc_PartPurchase_BypassOff_LegacyCostMismatch_WarnsDelta()
        {
            // #451 inverse: the pre-#451 shape — action FundsSpent=part.cost (450) but
            // KSP's event delta is -entryCost (-800). Reconciler MUST WARN with a delta-
            // mismatch line so a regression that re-introduces the part.cost capture
            // surfaces immediately. This is the "bug visible" assertion: it pins the
            // diagnostic that fires when ledger and KSP disagree on which field to use.
            try
            {
                GameStateRecorder.BypassEntryPurchaseAfterResearchProviderForTesting = () => false;

                var events = new List<GameStateEvent>
                {
                    MakeKeyedFundsChanged(1600, 50000, 49200, "RnDPartPurchase")  // -800
                };
                var action = new GameAction
                {
                    UT = 1600,
                    Type = GameActionType.FundsSpending,
                    FundsSpendingSource = FundsSpendingSource.Other,
                    FundsSpent = 450f,                        // pre-#451 wrong value
                    DedupKey = "solidBooster.v2"
                };
                var ledger = new List<GameAction> { action };

                ReconcileKsc(events, ledger, action, 1600);

                Assert.Contains(logLines, l =>
                    l.Contains("[LedgerOrchestrator]") &&
                    l.Contains("KSC reconciliation (funds)") &&
                    l.Contains("delta mismatch"));
            }
            finally
            {
                GameStateRecorder.BypassEntryPurchaseAfterResearchProviderForTesting = null;
            }
        }

        // ================================================================
        // #438 phase E1 — commit-window coverage for action types the switch
        // previously missed (ContractAccept, FacilityUpgrade, FacilityRepair)
        // plus positive-match coverage for types the switch already handled
        // (ContractFail/Cancel penalties, milestone science, ScienceEarning).
        // ================================================================

        [Fact]
        public void Reconcile_ContractAcceptAdvance_MatchesStore_Silent()
        {
            // #438 gap #1: ContractAccept inside a commit window emits a
            // FundsChanged(ContractAdvance) delta of +AdvanceFunds. Without the
            // production fix this test would warn (emitted=0 vs store=+2000).
            var events = new List<GameStateEvent>
            {
                MakeFundsChanged(150, 20000, 22000)  // +2000
            };
            var newActions = new List<GameAction>
            {
                new GameAction
                {
                    UT = 150,
                    Type = GameActionType.ContractAccept,
                    ContractId = "c-adv",
                    AdvanceFunds = 2000f
                }
            };

            LedgerOrchestrator.ReconcileEarningsWindow(events, newActions,
                startUT: 100, endUT: 200);

            Assert.DoesNotContain(logLines, l => l.Contains("Earnings reconciliation"));
        }

        [Fact]
        public void Reconcile_ContractFailPenalty_MatchesStore_Silent()
        {
            // #438 gap #2: ContractFail penalties already handled by the switch;
            // pin the positive-match case so future refactors cannot silently
            // drop the FundsPenalty/RepPenalty subtraction.
            var events = new List<GameStateEvent>
            {
                MakeFundsChanged(150, 20000, 19000),  // -1000
                new GameStateEvent
                {
                    ut = 150,
                    eventType = GameStateEventType.ReputationChanged,
                    valueBefore = 10, valueAfter = 5
                }
            };
            var newActions = new List<GameAction>
            {
                new GameAction
                {
                    UT = 150,
                    Type = GameActionType.ContractFail,
                    ContractId = "cf1",
                    FundsPenalty = 1000f,
                    RepPenalty = 5f,
                    // #440B: rep penalty leg now reads EffectiveRep (signed negative).
                    EffectiveRep = -5f
                }
            };

            LedgerOrchestrator.ReconcileEarningsWindow(events, newActions,
                startUT: 100, endUT: 200);

            Assert.DoesNotContain(logLines, l => l.Contains("Earnings reconciliation"));
        }

        [Fact]
        public void Reconcile_ContractCancelPenalty_MatchesStore_Silent()
        {
            // #438 gap #2: symmetric pin for ContractCancel — same switch case as
            // ContractFail but a distinct GameActionType, so the positive-match
            // case deserves its own test.
            var events = new List<GameStateEvent>
            {
                MakeFundsChanged(150, 20000, 19000),  // -1000
                new GameStateEvent
                {
                    ut = 150,
                    eventType = GameStateEventType.ReputationChanged,
                    valueBefore = 10, valueAfter = 5
                }
            };
            var newActions = new List<GameAction>
            {
                new GameAction
                {
                    UT = 150,
                    Type = GameActionType.ContractCancel,
                    ContractId = "cc1",
                    FundsPenalty = 1000f,
                    RepPenalty = 5f,
                    // #440B: rep penalty leg now reads EffectiveRep (signed negative).
                    EffectiveRep = -5f
                }
            };

            LedgerOrchestrator.ReconcileEarningsWindow(events, newActions,
                startUT: 100, endUT: 200);

            Assert.DoesNotContain(logLines, l => l.Contains("Earnings reconciliation"));
        }

        [Fact]
        public void Reconcile_MilestoneAchievementWithScience_MatchesStore_Silent()
        {
            // #438 gap #3: extend the existing milestone test with a science-bearing
            // milestone. The switch already sums MilestoneScienceAwarded into
            // emittedSciDelta; this pins the three-channel positive match.
            var events = new List<GameStateEvent>
            {
                MakeFundsChanged(150, 0, 3000),
                new GameStateEvent
                {
                    ut = 150,
                    eventType = GameStateEventType.ReputationChanged,
                    valueBefore = 0, valueAfter = 5
                },
                new GameStateEvent
                {
                    ut = 150,
                    eventType = GameStateEventType.ScienceChanged,
                    valueBefore = 0, valueAfter = 20
                }
            };
            var newActions = new List<GameAction>
            {
                new GameAction
                {
                    UT = 150,
                    Type = GameActionType.MilestoneAchievement,
                    MilestoneId = "Mun/Landing",
                    MilestoneFundsAwarded = 3000f,
                    MilestoneRepAwarded = 5f,
                    MilestoneScienceAwarded = 20f,
                    // #440B: rep leg reads EffectiveRep; under identity curve matches raw.
                    Effective = true,
                    EffectiveRep = 5f
                }
            };

            LedgerOrchestrator.ReconcileEarningsWindow(events, newActions,
                startUT: 100, endUT: 200);

            Assert.DoesNotContain(logLines, l => l.Contains("Earnings reconciliation"));
        }

        [Fact]
        public void Reconcile_ScienceEarningMatchesStore_Silent()
        {
            // #438 gap #4: only the mismatch/negative shape is pinned today
            // (Reconcile_ScienceMismatch_LogsWarn). Pin the symmetric positive
            // case for a standalone ScienceEarning inside the window.
            var events = new List<GameStateEvent>
            {
                new GameStateEvent
                {
                    ut = 150,
                    eventType = GameStateEventType.ScienceChanged,
                    valueBefore = 0, valueAfter = 16.44
                }
            };
            var newActions = new List<GameAction>
            {
                new GameAction
                {
                    UT = 150,
                    Type = GameActionType.ScienceEarning,
                    SubjectId = "surfaceSample@Mun",
                    ScienceAwarded = 16.44f,
                    // #440B: reads EffectiveScience (post-subject-cap). Under identity
                    // (subject not capped) EffectiveScience equals ScienceAwarded.
                    Effective = true,
                    EffectiveScience = 16.44f
                }
            };

            LedgerOrchestrator.ReconcileEarningsWindow(events, newActions,
                startUT: 100, endUT: 200);

            Assert.DoesNotContain(logLines, l => l.Contains("Earnings reconciliation"));
        }

        [Fact]
        public void Reconcile_WorldFirstProgressReward_MatchesStore_Silent()
        {
            // #438 gap #5 (reconcile-side half): feed a MilestoneAchievement shaped
            // exactly like what GameStateEventConverter.ConvertMilestoneAchieved
            // produces from a world-first progress-reward detail string and assert
            // the three store deltas reconcile silently. The zero-science channel
            // is represented by omitting the ScienceChanged event (delta=0 side).
            var events = new List<GameStateEvent>
            {
                MakeFundsChanged(100, 0, 4800),
                new GameStateEvent
                {
                    ut = 100,
                    eventType = GameStateEventType.ReputationChanged,
                    valueBefore = 0, valueAfter = 2
                }
            };
            var newActions = new List<GameAction>
            {
                new GameAction
                {
                    UT = 100,
                    Type = GameActionType.MilestoneAchievement,
                    MilestoneId = "RecordsSpeed/Kerbin",
                    MilestoneFundsAwarded = 4800f,
                    MilestoneRepAwarded = 2f,
                    MilestoneScienceAwarded = 0f,
                    // #440B: rep leg reads EffectiveRep; identity curve -> matches raw.
                    Effective = true,
                    EffectiveRep = 2f
                }
            };

            LedgerOrchestrator.ReconcileEarningsWindow(events, newActions,
                startUT: 50, endUT: 200);

            Assert.DoesNotContain(logLines, l => l.Contains("Earnings reconciliation"));
        }

        [Fact]
        public void Reconcile_FacilityUpgrade_MatchesStore_Silent()
        {
            // #438 gap #6 (upgrade half): without the production fix the store
            // sees -75000 and the emitted side sees 0, producing a false
            // "Earnings reconciliation (funds)" WARN. Post-fix: silent.
            var events = new List<GameStateEvent>
            {
                MakeFundsChanged(150, 200000, 125000)  // -75000
            };
            var newActions = new List<GameAction>
            {
                new GameAction
                {
                    UT = 150,
                    Type = GameActionType.FacilityUpgrade,
                    FacilityId = "VehicleAssemblyBuilding",
                    ToLevel = 2,
                    FacilityCost = 75000f
                }
            };

            LedgerOrchestrator.ReconcileEarningsWindow(events, newActions,
                startUT: 100, endUT: 200);

            Assert.DoesNotContain(logLines, l => l.Contains("Earnings reconciliation"));
        }

        [Fact]
        public void Reconcile_FacilityRepair_MatchesStore_Silent()
        {
            // #438 gap #6 (repair half): same production fix covers both the
            // upgrade and repair branches so the symmetric pair is pinned.
            var events = new List<GameStateEvent>
            {
                MakeFundsChanged(150, 100000, 88000)  // -12000
            };
            var newActions = new List<GameAction>
            {
                new GameAction
                {
                    UT = 150,
                    Type = GameActionType.FacilityRepair,
                    FacilityId = "LaunchPad",
                    FacilityCost = 12000f
                }
            };

            LedgerOrchestrator.ReconcileEarningsWindow(events, newActions,
                startUT: 100, endUT: 200);

            Assert.DoesNotContain(logLines, l => l.Contains("Earnings reconciliation"));
        }

        // ================================================================
        // #440B -- switch from raw to post-walk Transformed*/EffectiveRep/
        // EffectiveScience reads. These tests pin the swap at each swapped
        // switch leg, the Effective gates, the subject-cap behavior change,
        // the headline double-WARN closure, and the timing invariant.
        // ================================================================

        [Fact]
        public void Reconcile_ContractComplete_TransformedFundsReward_Silent()
        {
            // #440B positive: the switch reads TransformedFundsReward, not FundsReward.
            // Raw is 1000 (simulating a future non-identity transform), but the walk
            // produced 800 and KSP actually credited 800. No WARN.
            var events = new List<GameStateEvent>
            {
                MakeFundsChanged(150, 0, 800)
            };
            var newActions = new List<GameAction>
            {
                new GameAction
                {
                    UT = 150,
                    Type = GameActionType.ContractComplete,
                    ContractId = "c1",
                    Effective = true,
                    FundsReward = 1000f,              // raw (pre-transform)
                    TransformedFundsReward = 800f,    // walk output
                    RepReward = 0f,
                    EffectiveRep = 0f,
                    ScienceReward = 0f,
                    TransformedScienceReward = 0f
                }
            };

            LedgerOrchestrator.ReconcileEarningsWindow(events, newActions,
                startUT: 100, endUT: 200);

            Assert.DoesNotContain(logLines, l => l.Contains("Earnings reconciliation"));
            // Log-assertion: a commit-time summary log should not warn; verify the
            // action type was processed (no false positive on the swapped leg).
            Assert.DoesNotContain(logLines, l =>
                l.Contains("Earnings reconciliation (funds)") && l.Contains("1000"));
        }

        [Fact]
        public void Reconcile_ContractComplete_TransformedFundsReward_RawDelta_Warns()
        {
            // #440B inverse pin: store-side observed a raw-shaped delta (+1000) while
            // the walk produced TransformedFundsReward=800. The switch reads 800 and
            // WARNs because store (+1000) != emitted (+800).
            var events = new List<GameStateEvent>
            {
                MakeFundsChanged(150, 0, 1000)   // raw-aligned
            };
            var newActions = new List<GameAction>
            {
                new GameAction
                {
                    UT = 150,
                    Type = GameActionType.ContractComplete,
                    ContractId = "c1",
                    Effective = true,
                    FundsReward = 1000f,
                    TransformedFundsReward = 800f,
                    RepReward = 0f,
                    EffectiveRep = 0f,
                    ScienceReward = 0f,
                    TransformedScienceReward = 0f
                }
            };

            LedgerOrchestrator.ReconcileEarningsWindow(events, newActions,
                startUT: 100, endUT: 200);

            Assert.Contains(logLines, l =>
                l.Contains("[LedgerOrchestrator]") &&
                l.Contains("Earnings reconciliation (funds)") &&
                l.Contains("1000") && l.Contains("800"));
        }

        [Fact]
        public void Reconcile_ContractComplete_NotEffective_SkipsEmitted_Silent()
        {
            // #440B gate: Effective=false (duplicate completion). The switch must skip
            // the entire ContractComplete case so raw FundsReward does not leak into
            // emittedFundsDelta. Store reflects zero (no real credit fired). No WARN.
            var events = new List<GameStateEvent>();   // no FundsChanged
            var newActions = new List<GameAction>
            {
                new GameAction
                {
                    UT = 150,
                    Type = GameActionType.ContractComplete,
                    ContractId = "c-dup",
                    Effective = false,                 // duplicate -- walk skips credit
                    FundsReward = 5000f,               // raw non-zero (would leak without gate)
                    // All three post-walk fields are non-zero as well, so the gate is the
                    // only thing keeping the emitted deltas at zero: with it removed the
                    // arm below it adds 5000 / 3 / 20 against an empty store and WARNs.
                    TransformedFundsReward = 5000f,
                    EffectiveRep = 3f,
                    TransformedScienceReward = 20f
                }
            };

            LedgerOrchestrator.ReconcileEarningsWindow(events, newActions,
                startUT: 100, endUT: 200);

            Assert.DoesNotContain(logLines, l => l.Contains("Earnings reconciliation"));
        }

        [Fact]
        public void Reconcile_MilestoneAchievement_NotEffective_SkipsEmitted_Silent()
        {
            // #440B gate: duplicate milestone (Effective=false) must not leak raw
            // MilestoneFundsAwarded into emittedFundsDelta. Mirrors ReconcilePostWalk.
            var events = new List<GameStateEvent>();
            var newActions = new List<GameAction>
            {
                new GameAction
                {
                    UT = 150,
                    Type = GameActionType.MilestoneAchievement,
                    MilestoneId = "FirstLaunch",
                    Effective = false,
                    MilestoneFundsAwarded = 3000f,
                    MilestoneRepAwarded = 5f,
                    MilestoneScienceAwarded = 20f,
                    EffectiveRep = 0f
                }
            };

            LedgerOrchestrator.ReconcileEarningsWindow(events, newActions,
                startUT: 100, endUT: 200);

            Assert.DoesNotContain(logLines, l => l.Contains("Earnings reconciliation"));
        }

        [Fact]
        public void Reconcile_MilestoneAchievement_OtherRecordingProgressionIgnored_Silent()
        {
            var events = new List<GameStateEvent>
            {
                MakeKeyedFundsChanged(150, 50000, 52880, "Progression", recordingId: "rec-parent"),
                MakeKeyedFundsChanged(150, 52880, 53360, "Progression", recordingId: "rec-child")
            };
            var newActions = new List<GameAction>
            {
                new GameAction
                {
                    UT = 150,
                    Type = GameActionType.MilestoneAchievement,
                    RecordingId = "rec-parent",
                    MilestoneId = "RecordsSpeed",
                    Effective = true,
                    MilestoneFundsAwarded = 2880f
                }
            };

            LedgerOrchestrator.ReconcileEarningsWindow(
                events,
                newActions,
                startUT: 100,
                endUT: 200,
                recordingId: "rec-parent");

            Assert.DoesNotContain(logLines, l => l.Contains("Earnings reconciliation"));
            Assert.Contains(logLines, l =>
                l.Contains("[LedgerOrchestrator]") &&
                l.Contains("ReconcileEarningsWindow: skipped 1 event(s) tagged to other recordings") &&
                l.Contains("scope='rec-parent'"));
        }

        [Fact]
        public void Reconcile_ScienceEarning_AtSubjectCap_EffectiveScienceZero_Silent()
        {
            // #440B on-main behaviour change: a capped subject has ScienceAwarded > 0
            // but EffectiveScience = 0 (ScienceModule applied the per-subject cap).
            // Store does not fire ScienceChanged for a zero credit, so under the raw
            // read the pre-fix switch would WARN (emitted +16.44 vs store 0). Post-fix
            // reads EffectiveScience = 0 and stays silent. See plan risk R4.
            var events = new List<GameStateEvent>();   // no ScienceChanged fired
            var newActions = new List<GameAction>
            {
                new GameAction
                {
                    UT = 150,
                    Type = GameActionType.ScienceEarning,
                    SubjectId = "crewReport@KerbinSrfLanded",
                    Effective = true,
                    ScienceAwarded = 16.44f,           // raw pre-cap
                    EffectiveScience = 0f              // subject at cap
                }
            };

            LedgerOrchestrator.ReconcileEarningsWindow(events, newActions,
                startUT: 100, endUT: 200);

            Assert.DoesNotContain(logLines, l => l.Contains("Earnings reconciliation"));
        }

        [Fact]
        public void Reconcile_DoubleWarn_BothHooksReadSameDerivedValue_SingleWarn()
        {
            // #440B headline regression guard. Both ReconcileEarningsWindow (commit-path)
            // and ReconcilePostWalk (rewind-path) must read the SAME derived value for a
            // ContractComplete funds leg. Before #440B the commit-path read raw
            // FundsReward and the post-walk read TransformedFundsReward; on a non-identity
            // transform they WARNed with opposing shapes (one saying 1000 vs 800, the
            // other 800 vs 1000). Post-fix: both agree on 800 always.

            // Case 1: transformed matches KSP. Both hooks must stay silent.
            var events1 = new List<GameStateEvent>
            {
                MakeKeyedFundsChanged(500, 0, 800, "ContractReward")
            };
            var action1 = new GameAction
            {
                UT = 500,
                Type = GameActionType.ContractComplete,
                ContractId = "c-dbl-1",
                Effective = true,
                FundsReward = 1000f,
                TransformedFundsReward = 800f,
                EffectiveRep = 0f,
                TransformedScienceReward = 0f
            };
            var actions1 = new List<GameAction> { action1 };

            LedgerOrchestrator.ReconcileEarningsWindow(events1, actions1,
                startUT: 450, endUT: 550);
            LedgerOrchestrator.ReconcilePostWalk(events1, actions1, utCutoff: null);

            Assert.DoesNotContain(logLines, l => l.Contains("Earnings reconciliation (funds)"));
            Assert.DoesNotContain(logLines, l => l.Contains("Earnings reconciliation (post-walk, funds)"));

            // Case 2: transformed diverges from KSP. Both hooks WARN with the SAME
            // expected=800 and observed=1000 (not opposing 1000-vs-800 / 800-vs-1000).
            logLines.Clear();
            var events2 = new List<GameStateEvent>
            {
                MakeKeyedFundsChanged(500, 0, 1000, "ContractReward")
            };
            var action2 = new GameAction
            {
                UT = 500,
                Type = GameActionType.ContractComplete,
                ContractId = "c-dbl-2",
                Effective = true,
                FundsReward = 1000f,
                TransformedFundsReward = 800f,
                EffectiveRep = 0f,
                TransformedScienceReward = 0f
            };
            var actions2 = new List<GameAction> { action2 };

            LedgerOrchestrator.ReconcileEarningsWindow(events2, actions2,
                startUT: 450, endUT: 550);
            LedgerOrchestrator.ReconcilePostWalk(events2, actions2, utCutoff: null);

            Assert.Contains(logLines, l =>
                l.Contains("Earnings reconciliation (funds)") && l.Contains("800"));
            Assert.Contains(logLines, l =>
                l.Contains("Earnings reconciliation (post-walk, funds)") && l.Contains("800"));

            // Case 3: the exact double-WARN scenario the #440B TODO flagged.
            // Transformed matches KSP (800 vs 800), raw is stale at 1000.
            // Pre-fix the commit-path would WARN (1000 vs 800) while post-walk was silent.
            // Post-fix: both silent. This closes the divergence.
            logLines.Clear();
            var events3 = new List<GameStateEvent>
            {
                MakeKeyedFundsChanged(500, 0, 800, "ContractReward")
            };
            var action3 = new GameAction
            {
                UT = 500,
                Type = GameActionType.ContractComplete,
                ContractId = "c-dbl-3",
                Effective = true,
                FundsReward = 1000f,                // stale raw
                TransformedFundsReward = 800f,      // walk output matches KSP
                EffectiveRep = 0f,
                TransformedScienceReward = 0f
            };
            var actions3 = new List<GameAction> { action3 };

            LedgerOrchestrator.ReconcileEarningsWindow(events3, actions3,
                startUT: 450, endUT: 550);
            LedgerOrchestrator.ReconcilePostWalk(events3, actions3, utCutoff: null);

            Assert.DoesNotContain(logLines, l => l.Contains("Earnings reconciliation (funds)"));
            Assert.DoesNotContain(logLines, l => l.Contains("Earnings reconciliation (post-walk, funds)"));
        }

        [Fact]
        public void Reconcile_CalledBeforeRecalculate_ReadsZeroDerived_WarnsVisibly()
        {
            // #440B timing invariant I2. Documents the failure mode when the production
            // caller reorders ReconcileEarningsWindow to run BEFORE RecalculateAndPatch:
            // TransformedFundsReward defaults to 0, so the switch reads 0 and WARNs on
            // every ContractComplete. If this test ever stops firing, someone silently
            // re-broke the ordering contract.
            var events = new List<GameStateEvent>
            {
                MakeFundsChanged(150, 0, 5000)
            };
            var newActions = new List<GameAction>
            {
                new GameAction
                {
                    UT = 150,
                    Type = GameActionType.ContractComplete,
                    ContractId = "c-pre-walk",
                    Effective = true,
                    FundsReward = 5000f,
                    // TransformedFundsReward intentionally left as 0f default
                    // (simulates pre-walk state).
                    EffectiveRep = 0f,
                    TransformedScienceReward = 0f
                }
            };

            LedgerOrchestrator.ReconcileEarningsWindow(events, newActions,
                startUT: 100, endUT: 200);

            Assert.Contains(logLines, l =>
                l.Contains("[LedgerOrchestrator]") &&
                l.Contains("Earnings reconciliation (funds)") &&
                l.Contains("5000") && l.Contains("0"));
        }

        [Fact]
        public void Reconcile_LateTaggedMilestoneFunds_NoWarn()
        {
            // BUG-A: a Mun-firsts milestone reward fires after a time-warp, far past the
            // recording's launch-only trajectory window, but stays tagged to the live
            // recording. The converter now emits a MilestoneAchievement for it, so the
            // store-side reconciler must also count the late tagged FundsChanged delta;
            // otherwise it cries "missing earning channel" on a correct commit.
            var events = new List<GameStateEvent>
            {
                new GameStateEvent
                {
                    ut = 241025.4,                                 // past endUT
                    eventType = GameStateEventType.FundsChanged,
                    key = "Progression",
                    valueBefore = 100000, valueAfter = 105000,     // +5000
                    recordingId = "rec"
                }
            };
            var newActions = new List<GameAction>
            {
                new GameAction
                {
                    UT = 241025.4,
                    Type = GameActionType.MilestoneAchievement,
                    RecordingId = "rec",
                    MilestoneId = "Mun/Landing",
                    MilestoneFundsAwarded = 5000f,
                    Effective = true
                }
            };

            LedgerOrchestrator.ReconcileEarningsWindow(events, newActions,
                startUT: 203697.7, endUT: 203840.7, recordingId: "rec");

            Assert.DoesNotContain(logLines, l => l.Contains("Earnings reconciliation"));
        }

        [Fact]
        public void Reconcile_LateTaggedFundsWithNoEmittedAction_StillWarns()
        {
            // The widened store window must not blind the reconciler: a genuinely
            // unmatched late tagged funds delta is still a leak and must WARN.
            var events = new List<GameStateEvent>
            {
                new GameStateEvent
                {
                    ut = 241025.4,
                    eventType = GameStateEventType.FundsChanged,
                    key = "Progression",
                    valueBefore = 0, valueAfter = 5000,
                    recordingId = "rec"
                }
            };
            var newActions = new List<GameAction>();  // nothing emitted

            LedgerOrchestrator.ReconcileEarningsWindow(events, newActions,
                startUT: 203697.7, endUT: 203840.7, recordingId: "rec");

            Assert.Contains(logLines, l =>
                l.Contains("[LedgerOrchestrator]") &&
                l.Contains("Earnings reconciliation (funds)") &&
                l.Contains("5000"));
        }

        [Fact]
        public void Reconcile_LateCrossRecordingFunds_IsExcluded()
        {
            // A late funds delta tagged to a DIFFERENT recording must not be folded into
            // this recording's store delta (that would invent a phantom mismatch).
            var events = new List<GameStateEvent>
            {
                new GameStateEvent
                {
                    ut = 241025.4,
                    eventType = GameStateEventType.FundsChanged,
                    key = "Progression",
                    valueBefore = 0, valueAfter = 5000,
                    recordingId = "rec-other"
                }
            };
            var newActions = new List<GameAction>();  // nothing emitted for "rec"

            LedgerOrchestrator.ReconcileEarningsWindow(events, newActions,
                startUT: 203697.7, endUT: 203840.7, recordingId: "rec");

            // The cross-recording late event is excluded from the store sum (0 == 0).
            Assert.DoesNotContain(logLines, l => l.Contains("Earnings reconciliation"));
        }

        // ==================================================================
        // Kerbal-death reputation penalty: self-paired by construction.
        //
        // CreateKerbalDeathRepPenaltyActions copies the recording-scoped
        // VesselLoss ReputationChanged event's UT and magnitude onto the row, so
        // the two are the SAME measurement seen from both sides of this walk.
        // On a re-commit of the recording (the re-fly merge tail re-commits the
        // death recording) DeduplicateAgainstLedger drops the fresh candidate
        // because the ledger already holds one, and the store side was then left
        // facing nothing: measured on CL-4-refly-crew-standin (2026-09-09_2158)
        // as "Earnings reconciliation (rep): store delta=-10.0 vs ledger emitted
        // delta=0.0 ... window=[69.1,124.1]". Both sides now exclude the pair.
        // ==================================================================

        private static GameStateEvent VesselLossRepEvent(
            double ut, string recordingId, double applied = 9.999828)
        {
            return new GameStateEvent
            {
                ut = ut,
                eventType = GameStateEventType.ReputationChanged,
                key = "VesselLoss",
                valueBefore = 0.0,
                valueAfter = -applied,
                recordingId = recordingId
            };
        }

        private static GameAction KerbalDeathRepRow(
            double ut, string recordingId, float applied = 9.999828f)
        {
            return new GameAction
            {
                UT = ut,
                Type = GameActionType.ReputationPenalty,
                RecordingId = recordingId,
                RepPenaltySource = ReputationPenaltySource.KerbalDeath,
                NominalPenalty = applied,
                EffectiveRep = -applied
            };
        }

        [Fact]
        public void Reconcile_KerbalDeathPenalty_FirstCommit_ExcludesBothSides_NoWarn()
        {
            var events = new List<GameStateEvent> { VesselLossRepEvent(124.06, "cl-pod-a") };
            var newActions = new List<GameAction> { KerbalDeathRepRow(124.06, "cl-pod-a") };

            LedgerOrchestrator.ReconcileEarningsWindow(events, newActions,
                startUT: 69.1, endUT: 124.1, recordingId: "cl-pod-a");

            Assert.DoesNotContain(logLines, l => l.Contains("Earnings reconciliation (rep)"));
            Assert.Contains(logLines, l =>
                l.Contains("ReconcileEarningsWindow: excluded 1 paired VesselLoss event(s) " +
                          "and 1 KerbalDeath penalty row(s)"));
        }

        [Fact]
        public void Reconcile_KerbalDeathPenalty_ReCommit_RowOnlyInLedger_NoWarn()
        {
            // The re-commit shape: dedup already removed the row from newActions,
            // so only the ledger carries it. This is the case that WARNed.
            Ledger.AddActions(new List<GameAction> { KerbalDeathRepRow(124.06, "cl-pod-a") });
            var events = new List<GameStateEvent> { VesselLossRepEvent(124.06, "cl-pod-a") };

            LedgerOrchestrator.ReconcileEarningsWindow(events, new List<GameAction>(),
                startUT: 69.1, endUT: 124.1, recordingId: "cl-pod-a");

            Assert.DoesNotContain(logLines, l => l.Contains("Earnings reconciliation (rep)"));
            Assert.Contains(logLines, l =>
                l.Contains("ReconcileEarningsWindow: excluded 1 paired VesselLoss event(s) " +
                          "and 0 KerbalDeath penalty row(s)"));
        }

        [Fact]
        public void Reconcile_VesselLossEventWithNoPairedRow_StillWarns()
        {
            // The unpaired direction: the producer refused (no dead crew), so the
            // event has no counterpart and the missing-channel WARN must survive.
            var events = new List<GameStateEvent> { VesselLossRepEvent(124.06, "cl-pod-a") };

            LedgerOrchestrator.ReconcileEarningsWindow(events, new List<GameAction>(),
                startUT: 69.1, endUT: 124.1, recordingId: "cl-pod-a");

            Assert.Contains(logLines, l =>
                l.Contains("Earnings reconciliation (rep)") &&
                l.Contains("store delta=-10.0") &&
                l.Contains("ledger emitted delta=0.0"));
            Assert.DoesNotContain(logLines, l =>
                l.Contains("ReconcileEarningsWindow: excluded"));
        }

        [Fact]
        public void Reconcile_KerbalDeathRowForAnotherRecording_DoesNotExcludeThisEvent()
        {
            // Recording identity is the pairing key, not the row type.
            Ledger.AddActions(new List<GameAction> { KerbalDeathRepRow(124.06, "cl-pod-b") });
            var events = new List<GameStateEvent> { VesselLossRepEvent(124.06, "cl-pod-a") };

            LedgerOrchestrator.ReconcileEarningsWindow(events, new List<GameAction>(),
                startUT: 69.1, endUT: 124.1, recordingId: "cl-pod-a");

            Assert.Contains(logLines, l => l.Contains("Earnings reconciliation (rep)"));
        }

        [Fact]
        public void Reconcile_NonDeathRepPenalty_StaysOnTheEmittedSide()
        {
            // The exclusion is scoped to the KerbalDeath source: a contract-fail
            // penalty in the same window must still balance its own event.
            var events = new List<GameStateEvent>
            {
                new GameStateEvent
                {
                    ut = 124.06,
                    eventType = GameStateEventType.ReputationChanged,
                    key = "ContractPenalty",
                    valueBefore = 0.0,
                    valueAfter = -25.0,
                    recordingId = "cl-pod-a"
                }
            };
            var newActions = new List<GameAction>
            {
                new GameAction
                {
                    UT = 124.06,
                    Type = GameActionType.ReputationPenalty,
                    RecordingId = "cl-pod-a",
                    RepPenaltySource = ReputationPenaltySource.ContractFail,
                    NominalPenalty = 25f,
                    EffectiveRep = -25f
                }
            };

            LedgerOrchestrator.ReconcileEarningsWindow(events, newActions,
                startUT: 69.1, endUT: 124.1, recordingId: "cl-pod-a");

            Assert.DoesNotContain(logLines, l => l.Contains("Earnings reconciliation (rep)"));
            Assert.DoesNotContain(logLines, l =>
                l.Contains("ReconcileEarningsWindow: excluded"));
        }

        // ---------- IsKerbalDeathPairedVesselLossEvent (pure) ----------

        [Fact]
        public void IsKerbalDeathPairedVesselLossEvent_UntaggedEvent_IsNeverPaired()
        {
            var rows = new List<GameAction> { KerbalDeathRepRow(124.06, "cl-pod-a") };
            var untagged = VesselLossRepEvent(124.06, "");

            Assert.False(LedgerOrchestrator.IsKerbalDeathPairedVesselLossEvent(
                untagged, rows, null));
        }

        [Fact]
        public void IsKerbalDeathPairedVesselLossEvent_WrongKeyOrGain_IsNotPaired()
        {
            var rows = new List<GameAction> { KerbalDeathRepRow(124.06, "cl-pod-a") };

            var otherKey = VesselLossRepEvent(124.06, "cl-pod-a");
            otherKey.key = "ContractPenalty";
            Assert.False(LedgerOrchestrator.IsKerbalDeathPairedVesselLossEvent(
                otherKey, rows, null));

            // A reputation GAIN under the same key is not a penalty capture.
            var gain = VesselLossRepEvent(124.06, "cl-pod-a");
            gain.valueBefore = 0.0;
            gain.valueAfter = 5.0;
            Assert.False(LedgerOrchestrator.IsKerbalDeathPairedVesselLossEvent(
                gain, rows, null));
        }

        [Fact]
        public void IsKerbalDeathPairedVesselLossEvent_ReadsEmittedAndLedgerSides()
        {
            var evt = VesselLossRepEvent(124.06, "cl-pod-a");
            var rows = new List<GameAction> { KerbalDeathRepRow(124.06, "cl-pod-a") };

            Assert.False(LedgerOrchestrator.IsKerbalDeathPairedVesselLossEvent(evt, null, null));
            Assert.True(LedgerOrchestrator.IsKerbalDeathPairedVesselLossEvent(evt, rows, null));
            Assert.True(LedgerOrchestrator.IsKerbalDeathPairedVesselLossEvent(evt, null, rows));
        }

        // ---------- the pair has to agree in MAGNITUDE, not just in shape ----------
        //
        // "Reconciled by construction" is a claim about ONE measurement seen from both
        // sides. A row carrying a different number is not that: dropping both sides would
        // cancel exactly the discrepancy this walk exists to surface, and a producer that
        // ever stopped copying the event's magnitude would go unreported forever.

        [Fact]
        public void IsKerbalDeathPairedVesselLossEvent_MagnitudeDisagrees_IsNotPaired()
        {
            var evt = VesselLossRepEvent(124.06, "cl-pod-a", applied: 5.0);
            var rows = new List<GameAction>
            {
                KerbalDeathRepRow(124.06, "cl-pod-a", applied: 9.999828f)
            };

            Assert.False(LedgerOrchestrator.IsKerbalDeathPairedVesselLossEvent(evt, rows, null));
            Assert.False(LedgerOrchestrator.IsKerbalDeathPairedVesselLossEvent(evt, null, rows));

            // Inside the rep tolerance the two are the same measurement and still pair:
            // stock's own -9.999828 for a nominal -10 is exactly this case.
            var nearlyEqual = new List<GameAction>
            {
                KerbalDeathRepRow(124.06, "cl-pod-a", applied: 10f)
            };
            Assert.True(LedgerOrchestrator.IsKerbalDeathPairedVesselLossEvent(
                VesselLossRepEvent(124.06, "cl-pod-a"), nearlyEqual, null));
        }

        [Fact]
        public void IsMagnitudePairedKerbalDeathRepPenaltyRow_ReadsTheRowSide()
        {
            var row = KerbalDeathRepRow(124.06, "cl-pod-a");
            var matching = new List<GameStateEvent> { VesselLossRepEvent(124.06, "cl-pod-a") };
            var drifted = new List<GameStateEvent>
            {
                VesselLossRepEvent(124.06, "cl-pod-a", applied: 5.0)
            };
            var otherRecording = new List<GameStateEvent>
            {
                VesselLossRepEvent(124.06, "cl-pod-b")
            };

            Assert.True(LedgerOrchestrator.IsMagnitudePairedKerbalDeathRepPenaltyRow(row, matching));
            Assert.False(LedgerOrchestrator.IsMagnitudePairedKerbalDeathRepPenaltyRow(row, drifted));
            Assert.False(LedgerOrchestrator.IsMagnitudePairedKerbalDeathRepPenaltyRow(row, otherRecording));
            Assert.False(LedgerOrchestrator.IsMagnitudePairedKerbalDeathRepPenaltyRow(row, null));
            // An untagged row has no recording to pair through.
            Assert.False(LedgerOrchestrator.IsMagnitudePairedKerbalDeathRepPenaltyRow(
                KerbalDeathRepRow(124.06, null), matching));
        }

        [Fact]
        public void Reconcile_KerbalDeathPenalty_MagnitudesDrifted_BothSidesCount_AndWarns()
        {
            // The row claims 9.999828, the capture it is supposed to be a copy of says
            // 5.0. Neither side may be dropped: store -5.0 vs emitted -10.0 is a real
            // divergence and must reach the log.
            var events = new List<GameStateEvent>
            {
                VesselLossRepEvent(124.06, "cl-pod-a", applied: 5.0)
            };
            var newActions = new List<GameAction>
            {
                KerbalDeathRepRow(124.06, "cl-pod-a", applied: 9.999828f)
            };

            LedgerOrchestrator.ReconcileEarningsWindow(events, newActions,
                startUT: 69.1, endUT: 124.1, recordingId: "cl-pod-a");

            Assert.Contains(logLines, l =>
                l.Contains("Earnings reconciliation (rep)") &&
                l.Contains("store delta=-5.0") &&
                l.Contains("ledger emitted delta=-10.0"));
            Assert.DoesNotContain(logLines, l =>
                l.Contains("ReconcileEarningsWindow: excluded"));
        }

        [Fact]
        public void Reconcile_KerbalDeathPenalty_LedgerRowMagnitudeDrifted_StillWarns()
        {
            // The re-commit direction of the same drift: the fresh candidate was deduped
            // away and the LEDGER carries the disagreeing row, so the store side has to
            // keep counting its event.
            Ledger.AddActions(new List<GameAction>
            {
                KerbalDeathRepRow(124.06, "cl-pod-a", applied: 5f)
            });
            var events = new List<GameStateEvent> { VesselLossRepEvent(124.06, "cl-pod-a") };

            LedgerOrchestrator.ReconcileEarningsWindow(events, new List<GameAction>(),
                startUT: 69.1, endUT: 124.1, recordingId: "cl-pod-a");

            Assert.Contains(logLines, l =>
                l.Contains("Earnings reconciliation (rep)") &&
                l.Contains("store delta=-10.0"));
            Assert.DoesNotContain(logLines, l =>
                l.Contains("ReconcileEarningsWindow: excluded"));
        }

        [Fact]
        public void Reconcile_KerbalDeathPenalty_MagnitudesAgreeAtAnotherValue_StaysQuiet()
        {
            // The pairing is not pinned to the CL-1 number: any row that agrees with its
            // own capture is one measurement and drops out of both sides silently.
            var events = new List<GameStateEvent>
            {
                VesselLossRepEvent(124.06, "cl-pod-a", applied: 4.0)
            };
            var newActions = new List<GameAction>
            {
                KerbalDeathRepRow(124.06, "cl-pod-a", applied: 4f)
            };

            LedgerOrchestrator.ReconcileEarningsWindow(events, newActions,
                startUT: 69.1, endUT: 124.1, recordingId: "cl-pod-a");

            Assert.DoesNotContain(logLines, l => l.Contains("Earnings reconciliation (rep)"));
            Assert.Contains(logLines, l =>
                l.Contains("ReconcileEarningsWindow: excluded 1 paired VesselLoss event(s) " +
                          "and 1 KerbalDeath penalty row(s)"));
        }

        // ---- EARNINGS-RECONCILIATION-BLIND-SPOTS ----

        private static GameStateEvent MakeRepEvent(double ut, double before, double after, string recordingId)
        {
            return new GameStateEvent
            {
                ut = ut,
                eventType = GameStateEventType.ReputationChanged,
                key = "Progression",
                valueBefore = before,
                valueAfter = after,
                recordingId = recordingId
            };
        }

        private static GameAction MakeInsideSeedRecordMilestone(double ut, float rep, string recordingId)
        {
            // The walk zeroes an inside-seed row's EffectiveRep (ReputationModule).
            return new GameAction
            {
                UT = ut,
                Type = GameActionType.MilestoneAchievement,
                MilestoneId = "RecordsAltitude",
                RecordingId = recordingId,
                MilestoneRepAwarded = rep,
                InsideReputationSeed = true,
                EffectiveRep = 0f
            };
        }

        [Fact]
        public void Reconcile_RecordBonusInsideReputationSeed_NoRepWarn()
        {
            // First commit on a save Parsek met mid-career: the seed was read off the live
            // pool, which already holds the record bonus, so the row is inside the seed.
            float pool = 120f;
            float moved = ReputationModule.ApplyReputationCurve(4f, pool).actualDelta;
            var events = new List<GameStateEvent> { MakeRepEvent(150, pool, pool + moved, "rec-seed") };
            var newActions = new List<GameAction> { MakeInsideSeedRecordMilestone(150, 4f, "rec-seed") };

            LedgerOrchestrator.ReconcileEarningsWindow(events, newActions,
                startUT: 100, endUT: 200, recordingId: "rec-seed");

            Assert.DoesNotContain(logLines, l => l.Contains("Earnings reconciliation (rep)"));
        }

        [Fact]
        public void Reconcile_InsideSeedRowWithARealGap_StillWarns()
        {
            // The store moved 12 rep, the inside-seed row accounts for 4 of it.
            var events = new List<GameStateEvent> { MakeRepEvent(150, 50, 62, "rec-seed-gap") };
            var newActions = new List<GameAction> { MakeInsideSeedRecordMilestone(150, 4f, "rec-seed-gap") };

            LedgerOrchestrator.ReconcileEarningsWindow(events, newActions,
                startUT: 100, endUT: 200, recordingId: "rec-seed-gap");

            Assert.Contains(logLines, l =>
                l.Contains("[LedgerOrchestrator]")
                && l.Contains("Earnings reconciliation (rep)")
                && l.Contains("store delta=12.0"));
        }

        [Fact]
        public void EstimateInsideSeedRowRep_CurvesAtTheStorePoolAndPassesPreCurvedThrough()
        {
            var events = new List<GameStateEvent>
            {
                MakeRepEvent(140, 300, 310, "r"),
                MakeRepEvent(150, 400, 403, "r"),
            };
            var milestone = MakeInsideSeedRecordMilestone(150, 4f, "r");
            Assert.Equal(
                ReputationModule.ApplyReputationCurve(4f, 400f).actualDelta,
                LedgerOrchestrator.EstimateInsideSeedRowRep(milestone, events, 100, 200, "r"));

            var between = MakeInsideSeedRecordMilestone(145, 4f, "r");
            Assert.Equal(
                ReputationModule.ApplyReputationCurve(4f, 310f).actualDelta,
                LedgerOrchestrator.EstimateInsideSeedRowRep(between, events, 100, 200, "r"));

            var death = new GameAction
            {
                UT = 150,
                Type = GameActionType.ReputationPenalty,
                RepPenaltySource = ReputationPenaltySource.KerbalDeath,
                NominalPenalty = 9.99f,
                InsideReputationSeed = true
            };
            Assert.Equal(-9.99f, LedgerOrchestrator.EstimateInsideSeedRowRep(death, events, 100, 200, "r"));

            var duplicate = MakeInsideSeedRecordMilestone(150, 4f, "r");
            duplicate.Effective = false;
            Assert.Equal(0f, LedgerOrchestrator.EstimateInsideSeedRowRep(duplicate, events, 100, 200, "r"));
        }

        [Fact]
        public void ResolveStoreRepPoolAtUT_ReadsOnlyInScopeInWindowEvents()
        {
            var events = new List<GameStateEvent>
            {
                MakeRepEvent(120, 10, 20, "other"),
                MakeRepEvent(130, 30, 40, "mine"),
                MakeRepEvent(90, 1, 2, "mine"),
            };
            Assert.Equal(40.0, LedgerOrchestrator.ResolveStoreRepPoolAtUT(events, 150, 100, 200, "mine"));
            Assert.Equal(30.0, LedgerOrchestrator.ResolveStoreRepPoolAtUT(events, 110, 100, 200, "mine"));
            Assert.Equal(0.0, LedgerOrchestrator.ResolveStoreRepPoolAtUT(null, 110, 100, 200, "mine"));
        }

        [Fact]
        public void Reconcile_StrategyConversionRowInLedgerInsideWindow_NoFundsWarn()
        {
            // Leadership Initiative scales a milestone's funds: the store sees the NET
            // +15000, the commit's milestone row carries the configured 10000, and the
            // conversion door filed the 5000 uplift straight into the ledger.
            Ledger.ResetForTesting();
            try
            {
                Ledger.AddAction(new GameAction
                {
                    UT = 150,
                    Type = GameActionType.FundsEarning,
                    FundsSource = FundsEarningSource.Strategy,
                    FundsAwarded = 5000f,
                    RecordingId = "rec-li"
                });
                var events = new List<GameStateEvent>
                {
                    new GameStateEvent
                    {
                        ut = 150, eventType = GameStateEventType.FundsChanged,
                        key = "Progression", valueBefore = 1000, valueAfter = 16000,
                        recordingId = "rec-li"
                    }
                };
                var newActions = new List<GameAction>
                {
                    new GameAction
                    {
                        UT = 150, Type = GameActionType.MilestoneAchievement,
                        MilestoneId = "FirstLaunch", RecordingId = "rec-li",
                        MilestoneFundsAwarded = 10000f
                    }
                };

                LedgerOrchestrator.ReconcileEarningsWindow(events, newActions,
                    startUT: 100, endUT: 200, recordingId: "rec-li");

                Assert.DoesNotContain(logLines, l => l.Contains("Earnings reconciliation (funds)"));
            }
            finally
            {
                Ledger.ResetForTesting();
            }
        }

        [Fact]
        public void Reconcile_StrategyConversionRowOfAnotherRecording_IsNotFolded()
        {
            Ledger.ResetForTesting();
            try
            {
                Ledger.AddAction(new GameAction
                {
                    UT = 150,
                    Type = GameActionType.FundsEarning,
                    FundsSource = FundsEarningSource.Strategy,
                    FundsAwarded = 5000f,
                    RecordingId = "rec-other"
                });
                var events = new List<GameStateEvent>
                {
                    new GameStateEvent
                    {
                        ut = 150, eventType = GameStateEventType.FundsChanged,
                        key = "Progression", valueBefore = 1000, valueAfter = 16000,
                        recordingId = "rec-li2"
                    }
                };
                var newActions = new List<GameAction>
                {
                    new GameAction
                    {
                        UT = 150, Type = GameActionType.MilestoneAchievement,
                        MilestoneId = "FirstLaunch", RecordingId = "rec-li2",
                        MilestoneFundsAwarded = 10000f
                    }
                };

                LedgerOrchestrator.ReconcileEarningsWindow(events, newActions,
                    startUT: 100, endUT: 200, recordingId: "rec-li2");

                Assert.Contains(logLines, l =>
                    l.Contains("Earnings reconciliation (funds)")
                    && l.Contains("store delta=15000.0")
                    && l.Contains("ledger emitted delta=10000.0"));
            }
            finally
            {
                Ledger.ResetForTesting();
            }
        }

        [Fact]
        public void AppendInWindowStrategyConversionRows_ScopeWindowAndNoDoubleCount()
        {
            var inWindow = new GameAction
            {
                UT = 150, Type = GameActionType.ReputationEarning,
                RepSource = ReputationSource.Strategy, NominalRep = 1f, RecordingId = "r"
            };
            var lateTagged = new GameAction
            {
                UT = 250, Type = GameActionType.FundsSpending,
                FundsSpendingSource = FundsSpendingSource.StrategyConverter, FundsSpent = 3f,
                RecordingId = "r"
            };
            var early = new GameAction
            {
                UT = 50, Type = GameActionType.FundsEarning,
                FundsSource = FundsEarningSource.Strategy, FundsAwarded = 7f, RecordingId = "r"
            };
            var untagged = new GameAction
            {
                UT = 150, Type = GameActionType.FundsEarning,
                FundsSource = FundsEarningSource.Strategy, FundsAwarded = 9f
            };
            var notConversion = new GameAction
            {
                UT = 150, Type = GameActionType.FundsEarning,
                FundsSource = FundsEarningSource.Recovery, FundsAwarded = 11f, RecordingId = "r"
            };
            var alreadyNew = new GameAction
            {
                UT = 150, Type = GameActionType.StrategyScienceCredit,
                ScienceAwarded = 2f, RecordingId = "r"
            };
            var unseenAward = new GameAction
            {
                UT = 180, Type = GameActionType.FundsEarning,
                FundsSource = FundsEarningSource.Strategy, FundsAwarded = 13f, RecordingId = "r"
            };
            var ledger = new List<GameAction> { inWindow, lateTagged, early, untagged, notConversion, alreadyNew, unseenAward };
            var newActions = new List<GameAction> { alreadyNew };

            // The store side sees each award at its row's moment (the late one is owned by tag).
            var events = new List<GameStateEvent>
            {
                new GameStateEvent { ut = 150, eventType = GameStateEventType.FundsChanged, valueBefore = 0, valueAfter = 10, recordingId = "r" },
                new GameStateEvent { ut = 250, eventType = GameStateEventType.FundsChanged, valueBefore = 10, valueAfter = 20, recordingId = "r" },
                new GameStateEvent { ut = 150, eventType = GameStateEventType.FundsChanged, valueBefore = 20, valueAfter = 30 },
            };
            var walk = new List<GameAction>(newActions);
            int folded = LedgerOrchestrator.AppendInWindowStrategyConversionRows(
                walk, newActions, ledger, 100, 200, "r", events, out int unseen);
            Assert.Equal(2, folded);
            Assert.Equal(1, unseen);
            Assert.DoesNotContain(unseenAward, walk);
            Assert.Contains(inWindow, walk);
            Assert.Contains(lateTagged, walk);
            Assert.DoesNotContain(early, walk);
            Assert.DoesNotContain(untagged, walk);
            Assert.DoesNotContain(notConversion, walk);
            Assert.Single(walk, a => ReferenceEquals(a, alreadyNew));

            // Unscoped: every conversion row in the window, untagged included; a tagged
            // row past the window end is not owned by any scope.
            var unscoped = new List<GameAction>();
            int unscopedFolded = LedgerOrchestrator.AppendInWindowStrategyConversionRows(
                unscoped, null, ledger, 100, 200, null, events, out _);
            Assert.Equal(3, unscopedFolded);
            Assert.Contains(untagged, unscoped);
            Assert.DoesNotContain(lateTagged, unscoped);
        }

        // ---------- Conversion rows of an award no side holds (MILESTONE-WATERMARK-AT-PREDICTED-TAIL-END) ----------
        // Fundraising Campaign's legs of the Laythe/Flyby milestone sit in the ledger tagged to the
        // recording. A re-commit of that recording after the award's events were pruned holds
        // neither the award's event nor its row (deduplicated); folding the legs alone read
        // `store delta=0.0 vs ledger emitted delta=532.6` at every later commit of the tree.

        private static GameAction MakeConverterFundsCredit(double ut, string milestoneId, float funds, string recordingId)
        {
            return new GameAction
            {
                UT = ut,
                Type = GameActionType.FundsEarning,
                FundsSource = FundsEarningSource.Strategy,
                FundsAwarded = funds,
                Effective = true,
                RecordingId = recordingId,
                ConversionCause = new ConversionCause
                {
                    Type = GameActionType.MilestoneAchievement,
                    SourcePool = StockPool.Reputation,
                    Key = milestoneId
                }.Format()
            };
        }

        [Fact]
        public void Reconcile_ReCommitAfterAwardPruned_ConversionLegsLeftOff_NoWarn()
        {
            Ledger.ResetForTesting();
            try
            {
                ParsekLog.VerboseOverrideForTesting = true;
                Ledger.AddActions(new List<GameAction>
                {
                    MakeConverterFundsCredit(222850540.9, "Laythe/Flyby", 532.6f, "74f7060e"),
                    MakeConverterRepDebit(222850540.9, "Laythe/Flyby", 0.5f, "74f7060e"),
                });

                LedgerOrchestrator.ReconcileEarningsWindow(new List<GameStateEvent>(), new List<GameAction>(),
                    startUT: 222850000, endUT: 222851000, recordingId: "74f7060e");

                Assert.DoesNotContain(logLines, l => l.Contains("Earnings reconciliation (funds)"));
                Assert.DoesNotContain(logLines, l => l.Contains("Earnings reconciliation (rep)"));
                Assert.Contains(logLines, l => l.Contains("ReconcileEarningsWindow: left 2 strategy conversion row(s) off the emitted side"));
            }
            finally
            {
                Ledger.ResetForTesting();
            }
        }

        [Fact]
        public void Reconcile_AwardRowWithNoStoreEvent_StillWarnsAsMissingChannel()
        {
            // A genuine missing channel: the commit's own milestone row pays 37200 and the store
            // captured nothing. The leg still nets the row down, and the Warn fires.
            Ledger.ResetForTesting();
            try
            {
                Ledger.AddAction(MakeConverterFundsCredit(150, "Laythe/Flyby", 532.6f, "rec-m"));
                var newActions = new List<GameAction>
                {
                    new GameAction
                    {
                        UT = 150, Type = GameActionType.MilestoneAchievement, MilestoneId = "Laythe/Flyby",
                        RecordingId = "rec-m", MilestoneFundsAwarded = 37200f, Effective = true
                    }
                };

                LedgerOrchestrator.ReconcileEarningsWindow(new List<GameStateEvent>(), newActions,
                    startUT: 100, endUT: 200, recordingId: "rec-m");

                Assert.Contains(logLines, l =>
                    l.Contains("Earnings reconciliation (funds)")
                    && l.Contains("store delta=0.0")
                    && l.Contains("ledger emitted delta=37732.6"));
            }
            finally
            {
                Ledger.ResetForTesting();
            }
        }

        [Fact]
        public void IsConversionRowAwardSeen_StoreEventAtTheMomentOrTheCauseRow()
        {
            var leg = MakeConverterFundsCredit(150, "Laythe/Flyby", 532.6f, "r");
            var award = new GameAction
            {
                UT = 150, Type = GameActionType.MilestoneAchievement, MilestoneId = "Laythe/Flyby", RecordingId = "r"
            };
            var otherAward = new GameAction
            {
                UT = 150, Type = GameActionType.MilestoneAchievement, MilestoneId = "Pol/Flyby", RecordingId = "r"
            };
            var atMoment = new List<GameStateEvent> { MakeRepChanged(150.05, 10, 11.4, "Progression", "r") };
            var otherTag = new List<GameStateEvent> { MakeRepChanged(150, 10, 11.4, "Progression", "x") };
            var tooFar = new List<GameStateEvent> { MakeRepChanged(151, 10, 11.4, "Progression", "r") };
            var notResource = new List<GameStateEvent>
            {
                new GameStateEvent { ut = 150, eventType = GameStateEventType.TechResearched, key = "t", recordingId = "r" }
            };

            Assert.True(LedgerOrchestrator.IsConversionRowAwardSeen(leg, null, atMoment, 100, 200, "r"));
            Assert.False(LedgerOrchestrator.IsConversionRowAwardSeen(leg, null, otherTag, 100, 200, "r"));
            Assert.False(LedgerOrchestrator.IsConversionRowAwardSeen(leg, null, tooFar, 100, 200, "r"));
            Assert.False(LedgerOrchestrator.IsConversionRowAwardSeen(leg, null, notResource, 100, 200, "r"));
            Assert.True(LedgerOrchestrator.IsConversionRowAwardSeen(leg, new List<GameAction> { award }, null, 100, 200, "r"));
            Assert.False(LedgerOrchestrator.IsConversionRowAwardSeen(leg, new List<GameAction> { otherAward }, null, 100, 200, "r"));
            Assert.False(LedgerOrchestrator.IsConversionRowAwardSeen(leg, null, null, 100, 200, "r"));
            Assert.False(LedgerOrchestrator.IsConversionRowAwardSeen(null, null, atMoment, 100, 200, "r"));
        }

        // ---------- Sub-threshold reputation legs (REP-WINDOW-RECONCILE-WARNS-ON-SUB-THRESHOLD-MILESTONE) ----------
        // GameStateRecorder ignores a ReputationChanged under 1.0, so a +0.7 milestone
        // award has no store event; the window reconcile must not read it as a missing
        // earning channel, while a leg at or above the threshold still WARNs.

        private static GameAction MakeMilestoneRow(double ut, float rep, string recordingId = null)
        {
            return new GameAction
            {
                UT = ut,
                Type = GameActionType.MilestoneAchievement,
                MilestoneId = "Kerbin/Orbit",
                MilestoneRepAwarded = rep,
                Effective = true,
                EffectiveRep = rep,
                RecordingId = recordingId
            };
        }

        private static GameStateEvent MakeRepChanged(
            double ut, double before, double after, string key, string recordingId = null)
        {
            return new GameStateEvent
            {
                ut = ut,
                eventType = GameStateEventType.ReputationChanged,
                key = key,
                valueBefore = before,
                valueAfter = after,
                recordingId = recordingId
            };
        }

        [Fact]
        public void IsUnobservableWindowRepLeg_SubThresholdMilestone_NoEvent_True()
        {
            var row = MakeMilestoneRow(150, 0.7f);
            Assert.True(LedgerOrchestrator.IsUnobservableWindowRepLeg(
                row, 0.7, new List<GameStateEvent>(), null));
            Assert.True(LedgerOrchestrator.IsUnobservableWindowRepLeg(row, 0.7, null, null));
        }

        [Fact]
        public void IsUnobservableWindowRepLeg_AtOrAboveThreshold_False()
        {
            Assert.False(LedgerOrchestrator.IsUnobservableWindowRepLeg(
                MakeMilestoneRow(150, 1.0f), 1.0, new List<GameStateEvent>(), null));
            Assert.False(LedgerOrchestrator.IsUnobservableWindowRepLeg(
                MakeMilestoneRow(150, 5f), 5.0, new List<GameStateEvent>(), null));
        }

        [Fact]
        public void IsUnobservableWindowRepLeg_ZeroLeg_False()
        {
            Assert.False(LedgerOrchestrator.IsUnobservableWindowRepLeg(
                MakeMilestoneRow(150, 0f), 0.0, new List<GameStateEvent>(), null));
        }

        [Fact]
        public void IsUnobservableWindowRepLeg_MatchingKeyedEventAtRowUt_False()
        {
            var events = new List<GameStateEvent> { MakeRepChanged(150.05, 10, 10.7, "Progression") };
            Assert.False(LedgerOrchestrator.IsUnobservableWindowRepLeg(
                MakeMilestoneRow(150, 0.7f), 0.7, events, null));
        }

        [Fact]
        public void IsUnobservableWindowRepLeg_EventOfOtherKeyTimeOrScope_DoesNotCount()
        {
            var events = new List<GameStateEvent>
            {
                MakeRepChanged(150, 10, 15, "ContractReward"),
                MakeRepChanged(151, 15, 17, "Progression"),
                MakeRepChanged(150, 17, 19, "Progression", recordingId: "other-rec")
            };
            Assert.True(LedgerOrchestrator.IsUnobservableWindowRepLeg(
                MakeMilestoneRow(150, 0.7f, "rec"), 0.7, events, "rec"));
        }

        [Fact]
        public void IsUnobservableWindowRepLeg_ReasonAwareAndUnkeyedRows_False()
        {
            // A decline penalty is captured at any size (reason-aware threshold).
            var decline = new GameAction
            {
                UT = 150,
                Type = GameActionType.ReputationPenalty,
                RepPenaltySource = ReputationPenaltySource.ContractDecline,
                NominalPenalty = 0.5f,
                EffectiveRep = -0.5f
            };
            Assert.False(LedgerOrchestrator.IsUnobservableWindowRepLeg(
                decline, -0.5, new List<GameStateEvent>(), null));

            // A strategy-sourced earning has no reason-keyed event at all: not this skip.
            var strategy = new GameAction
            {
                UT = 150,
                Type = GameActionType.ReputationEarning,
                RepSource = ReputationSource.Strategy,
                NominalRep = 0.5f,
                EffectiveRep = 0.5f
            };
            Assert.False(LedgerOrchestrator.IsUnobservableWindowRepLeg(
                strategy, 0.5, new List<GameStateEvent>(), null));
        }

        [Fact]
        public void Reconcile_SubThresholdMilestoneRep_NoStoreEvent_NoWarn()
        {
            // The 2026-12-08 Steam case: a +0.7 milestone award the recorder ignored.
            var newActions = new List<GameAction> { MakeMilestoneRow(3192800.0, 0.7f) };

            LedgerOrchestrator.ReconcileEarningsWindow(
                new List<GameStateEvent>(), newActions, startUT: 3192786.0, endUT: 3192931.4);

            Assert.DoesNotContain(logLines, l => l.Contains("Earnings reconciliation (rep)"));
            Assert.Contains(logLines, l =>
                l.Contains("[LedgerOrchestrator]")
                && l.Contains("ReconcileEarningsWindow: left 1 reputation leg(s) totalling 0.7")
                && l.Contains("below the ReputationChanged capture threshold"));
        }

        [Fact]
        public void Reconcile_SubThresholdMilestoneRep_BesideCapturedReward_NoWarn()
        {
            // A captured contract reward in the same window still pairs; only the
            // unobservable milestone leg is left out.
            var events = new List<GameStateEvent> { MakeRepChanged(160, 10, 15, "ContractReward") };
            var newActions = new List<GameAction>
            {
                MakeMilestoneRow(150, 0.7f),
                new GameAction
                {
                    UT = 160, Type = GameActionType.ContractComplete, ContractId = "c1",
                    RepReward = 5f, Effective = true, EffectiveRep = 5f
                }
            };

            LedgerOrchestrator.ReconcileEarningsWindow(events, newActions, startUT: 100, endUT: 200);

            Assert.DoesNotContain(logLines, l => l.Contains("Earnings reconciliation"));
        }

        // ---------- Strategy conversion legs of an unobserved award (REP-WINDOW-CONVERTER-LEG-OF-UNOBSERVED-MILESTONE) ----------
        // Fundraising Campaign takes a share of every reputation award inside the award, so
        // the recorder sees only the net change. When that net falls under the capture
        // threshold the award's leg is left off the emitted side; its conversion debit must
        // go with it (the 2026-12-18 Steam Jool 1 commit: store 5.6 vs emitted 5.0).

        private static GameAction MakeNamedMilestoneRow(double ut, string id, float rep, string recordingId)
        {
            var row = MakeMilestoneRow(ut, rep, recordingId);
            row.MilestoneId = id;
            return row;
        }

        private static GameAction MakeConverterRepDebit(double ut, string milestoneId, float amount, string recordingId)
        {
            return new GameAction
            {
                UT = ut,
                Type = GameActionType.ReputationPenalty,
                RepPenaltySource = ReputationPenaltySource.StrategyConverter,
                NominalPenalty = amount,
                EffectiveRep = -amount,
                RecordingId = recordingId,
                ConversionCause = new ConversionCause
                {
                    Type = GameActionType.MilestoneAchievement,
                    SourcePool = StockPool.Reputation,
                    Key = milestoneId
                }.Format()
            };
        }

        [Fact]
        public void Reconcile_ConverterDebitOfUnobservedMilestone_IsLeftOffWithIt_NoWarn()
        {
            Ledger.ResetForTesting();
            try
            {
                // Flyby: 1.9 awarded, 0.5 converted, net +1.4 captured. Two science
                // milestones: 0.95 awarded, 0.25 converted each, net 0.7 never captured.
                Ledger.AddActions(new List<GameAction>
                {
                    MakeConverterRepDebit(150, "Jool/Flyby", 0.5f, "rec-j"),
                    MakeConverterRepDebit(160, "Jool/Science", 0.25f, "rec-j"),
                    MakeConverterRepDebit(170, "Tylo/Science", 0.25f, "rec-j"),
                });
                var events = new List<GameStateEvent>
                {
                    MakeRepChanged(150, 100, 101.4, "Progression", "rec-j")
                };
                var newActions = new List<GameAction>
                {
                    MakeNamedMilestoneRow(150, "Jool/Flyby", 1.9f, "rec-j"),
                    MakeNamedMilestoneRow(160, "Jool/Science", 0.95f, "rec-j"),
                    MakeNamedMilestoneRow(170, "Tylo/Science", 0.95f, "rec-j"),
                };

                LedgerOrchestrator.ReconcileEarningsWindow(events, newActions,
                    startUT: 100, endUT: 200, recordingId: "rec-j");

                Assert.DoesNotContain(logLines, l => l.Contains("Earnings reconciliation (rep)"));
                Assert.Contains(logLines, l =>
                    l.Contains("ReconcileEarningsWindow: left 4 reputation leg(s)")
                    && l.Contains("(strategy conversion legs of such awards: 2)"));
            }
            finally
            {
                Ledger.ResetForTesting();
            }
        }

        [Fact]
        public void Reconcile_ConverterDebitOfObservedMilestone_StaysCounted()
        {
            Ledger.ResetForTesting();
            try
            {
                // The award was captured (net +1.4), so its debit pairs and stays; a missing
                // store event for it still warns.
                Ledger.AddAction(MakeConverterRepDebit(150, "Jool/Flyby", 0.5f, "rec-k"));
                var newActions = new List<GameAction>
                {
                    MakeNamedMilestoneRow(150, "Jool/Flyby", 1.9f, "rec-k")
                };

                LedgerOrchestrator.ReconcileEarningsWindow(new List<GameStateEvent>(), newActions,
                    startUT: 100, endUT: 200, recordingId: "rec-k");

                Assert.Contains(logLines, l =>
                    l.Contains("Earnings reconciliation (rep)")
                    && l.Contains("ledger emitted delta=1.4"));
            }
            finally
            {
                Ledger.ResetForTesting();
            }
        }

        [Fact]
        public void IsConversionLegOfUnobservedCause_MatchesOnlyAReputationLegOfAListedCause()
        {
            var causes = new HashSet<string>(System.StringComparer.Ordinal)
            {
                "MilestoneAchievement|Jool/Science"
            };
            Assert.True(LedgerOrchestrator.IsConversionLegOfUnobservedCause(
                MakeConverterRepDebit(160, "Jool/Science", 0.25f, "r"), causes));
            Assert.False(LedgerOrchestrator.IsConversionLegOfUnobservedCause(
                MakeConverterRepDebit(160, "Jool/Flyby", 0.25f, "r"), causes));
            Assert.False(LedgerOrchestrator.IsConversionLegOfUnobservedCause(
                MakeConverterRepDebit(160, "Jool/Science", 0.25f, "r"), null));

            // A leg whose award paid in funds is not the unobserved reputation change.
            var fundsSourced = MakeConverterRepDebit(160, "Jool/Science", 0.25f, "r");
            fundsSourced.ConversionCause = new ConversionCause
            {
                Type = GameActionType.MilestoneAchievement,
                SourcePool = StockPool.Funds,
                Key = "Jool/Science"
            }.Format();
            Assert.False(LedgerOrchestrator.IsConversionLegOfUnobservedCause(fundsSourced, causes));

            // A row with no cause is not a caused leg.
            var plain = MakeConverterRepDebit(160, "Jool/Science", 0.25f, "r");
            plain.ConversionCause = null;
            Assert.False(LedgerOrchestrator.IsConversionLegOfUnobservedCause(plain, causes));
        }

        [Fact]
        public void Reconcile_AboveThresholdMilestoneRep_NoStoreEvent_StillWarns()
        {
            var newActions = new List<GameAction> { MakeMilestoneRow(150, 5f) };

            LedgerOrchestrator.ReconcileEarningsWindow(
                new List<GameStateEvent>(), newActions, startUT: 100, endUT: 200);

            Assert.Contains(logLines, l =>
                l.Contains("[WARN]")
                && l.Contains("Earnings reconciliation (rep)")
                && l.Contains("ledger emitted delta=5.0"));
            Assert.DoesNotContain(logLines, l => l.Contains("ReconcileEarningsWindow: left"));
        }

        [Fact]
        public void Reconcile_SubThresholdMilestoneRep_WithDisagreeingStoreEvent_StillWarns()
        {
            // A Progression event at the row's UT means the recorder did see a change
            // there, so the leg stays counted and the 3.0 vs 0.7 mismatch WARNs.
            var events = new List<GameStateEvent> { MakeRepChanged(150, 10, 13, "Progression") };
            var newActions = new List<GameAction> { MakeMilestoneRow(150, 0.7f) };

            LedgerOrchestrator.ReconcileEarningsWindow(events, newActions, startUT: 100, endUT: 200);

            Assert.Contains(logLines, l =>
                l.Contains("Earnings reconciliation (rep)")
                && l.Contains("store delta=3.0")
                && l.Contains("ledger emitted delta=0.7"));
        }
    }
}
