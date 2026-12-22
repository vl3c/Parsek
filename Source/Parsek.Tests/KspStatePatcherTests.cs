using System;
using System.Collections.Generic;
using System.Reflection;
using Contracts;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Tests for KspStatePatcher. Since KSP singletons (Funding.Instance,
    /// ResearchAndDevelopment.Instance, Reputation.Instance, ScenarioUpgradeableFacilities)
    /// are null in the test environment, these tests verify that null singletons are
    /// handled gracefully without crashing, and that logging occurs as expected.
    /// </summary>
    [Collection("Sequential")]
    public class KspStatePatcherTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();

        public KspStatePatcherTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = false;
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);

            // Ensure suppression flags start clean
            GameStateRecorder.SuppressResourceEvents = false;
            GameStateRecorder.IsReplayingActions = false;

            // FindObjectsOfType crashes outside Unity
            KspStatePatcher.SuppressUnityCallsForTesting = true;
            GameStateStore.SuppressLogging = true;
            GameStateStore.ResetForTesting();
            LedgerOrchestrator.ResetForTesting();
        }

        public void Dispose()
        {
            LedgerOrchestrator.ResetForTesting();
            GameStateStore.ResetForTesting();
            GameStateStore.SuppressLogging = false;
            KspStatePatcher.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
            GameStateRecorder.SuppressResourceEvents = false;
            GameStateRecorder.IsReplayingActions = false;
        }

        private int CountLogs(string subsystemToken, string messageToken)
        {
            int count = 0;
            foreach (string line in logLines)
            {
                if (line.Contains(subsystemToken) && line.Contains(messageToken))
                    count++;
            }

            return count;
        }

        // ================================================================
        // PatchScience — null singleton
        // ================================================================

        [Fact]
        public void PatchScience_NullSingleton_DoesNotCrash()
        {
            // ResearchAndDevelopment.Instance is null in test environment
            var module = new ScienceModule();
            module.ProcessAction(new GameAction
            {
                Type = GameActionType.ScienceEarning,
                SubjectId = "test@subject",
                ScienceAwarded = 10f,
                SubjectMaxValue = 50f
            });

            // Should not throw — null singleton is handled gracefully
            KspStatePatcher.PatchScience(module);

            Assert.Contains(logLines, l =>
                l.Contains("[KspStatePatcher]") && l.Contains("ResearchAndDevelopment.Instance is null"));
        }

        [Fact]
        public void PatchScience_NullModule_LogsWarning()
        {
            KspStatePatcher.PatchScience(null);

            Assert.Contains(logLines, l =>
                l.Contains("[KspStatePatcher]") && l.Contains("null ScienceModule"));
        }

        [Fact]
        public void AdjustSciencePatchTargetForPendingRecentTechResearch_HoldsBackUnmatchedDebit()
        {
            try
            {
                LedgerOrchestrator.NowUtProviderForTesting = () => 250.0;

                var evt = new GameStateEvent
                {
                    ut = 250.0,
                    eventType = GameStateEventType.ScienceChanged,
                    key = LedgerOrchestrator.TechResearchScienceReasonKey,
                    valueBefore = 35.0,
                    valueAfter = 10.0
                };
                GameStateStore.AddEvent(ref evt);
                Ledger.AddAction(new GameAction
                {
                    UT = 250.0,
                    Type = GameActionType.ScienceSpending,
                    Cost = 10f
                });

                double adjusted = KspStatePatcher.AdjustSciencePatchTargetForPendingRecentTechResearch(
                    targetScience: 25.0,
                    currentScience: 10f);

                Assert.Equal(10.0, adjusted, 3);
                Assert.Contains(logLines, l =>
                    l.Contains("[KspStatePatcher]") &&
                    l.Contains("holding back 15.0 pending tech-unlock science"));
            }
            finally
            {
                LedgerOrchestrator.NowUtProviderForTesting = null;
            }
        }

        [Fact]
        public void AdjustSciencePatchTargetForPendingRecentTechResearch_PreservesNonTechRefundPortion()
        {
            try
            {
                LedgerOrchestrator.NowUtProviderForTesting = () => 300.0;

                var evt = new GameStateEvent
                {
                    ut = 300.0,
                    eventType = GameStateEventType.ScienceChanged,
                    key = LedgerOrchestrator.TechResearchScienceReasonKey,
                    valueBefore = 20.0,
                    valueAfter = 10.0
                };
                GameStateStore.AddEvent(ref evt);
                Ledger.AddAction(new GameAction
                {
                    UT = 300.0,
                    Type = GameActionType.ScienceSpending,
                    Cost = 5f
                });

                double adjusted = KspStatePatcher.AdjustSciencePatchTargetForPendingRecentTechResearch(
                    targetScience: 18.0,
                    currentScience: 10f);

                Assert.Equal(13.0, adjusted, 3);
                Assert.Contains(logLines, l =>
                    l.Contains("[KspStatePatcher]") &&
                    l.Contains("holding back 5.0 pending tech-unlock science"));
            }
            finally
            {
                LedgerOrchestrator.NowUtProviderForTesting = null;
            }
        }

        [Fact]
        public void AdjustSciencePatchTargetForPendingRecentScienceEarning_HoldsForwardUnmatchedCredit()
        {
            try
            {
                LedgerOrchestrator.NowUtProviderForTesting = () => 250.0;

                // KSP just credited 12 science (recovery) but the ScienceEarning action
                // has not landed in the ledger yet, so the ledger target is still 0.
                var evt = new GameStateEvent
                {
                    ut = 250.0,
                    eventType = GameStateEventType.ScienceChanged,
                    key = LedgerOrchestrator.VesselRecoveryReasonKey,
                    valueBefore = 0.0,
                    valueAfter = 12.0
                };
                GameStateStore.AddEvent(ref evt);

                double adjusted = KspStatePatcher.AdjustSciencePatchTargetForPendingRecentScienceEarning(
                    targetScience: 0.0,
                    currentScience: 12f);

                // Held at KSP's current value instead of being clawed back to 0.
                Assert.Equal(12.0, adjusted, 3);
                Assert.Contains(logLines, l =>
                    l.Contains("[KspStatePatcher]") &&
                    l.Contains("holding forward 12.0 pending science earning"));
            }
            finally
            {
                LedgerOrchestrator.NowUtProviderForTesting = null;
            }
        }

        [Fact]
        public void AdjustSciencePatchTargetForPendingRecentScienceEarning_HoldsRemainderWhenPartiallyIngested()
        {
            try
            {
                LedgerOrchestrator.NowUtProviderForTesting = () => 300.0;

                var evt = new GameStateEvent
                {
                    ut = 300.0,
                    eventType = GameStateEventType.ScienceChanged,
                    key = LedgerOrchestrator.VesselRecoveryReasonKey,
                    valueBefore = 0.0,
                    valueAfter = 10.0
                };
                GameStateStore.AddEvent(ref evt);
                // 4 of the 10 credited science is already in the ledger.
                Ledger.AddAction(new GameAction
                {
                    UT = 300.0,
                    Type = GameActionType.ScienceEarning,
                    ScienceAwarded = 4f
                });

                double adjusted = KspStatePatcher.AdjustSciencePatchTargetForPendingRecentScienceEarning(
                    targetScience: 4.0,
                    currentScience: 10f);

                Assert.Equal(10.0, adjusted, 3);
                Assert.Contains(logLines, l =>
                    l.Contains("[KspStatePatcher]") &&
                    l.Contains("holding forward 6.0 pending science earning"));
            }
            finally
            {
                LedgerOrchestrator.NowUtProviderForTesting = null;
            }
        }

        [Fact]
        public void AdjustSciencePatchTargetForPendingRecentScienceEarning_NoOpWhenLedgerAtOrAbovePool()
        {
            try
            {
                LedgerOrchestrator.NowUtProviderForTesting = () => 400.0;

                // A pending credit exists, but the ledger target is already at/above the
                // KSP pool — the guard must not raise the target or mask a legit state.
                var evt = new GameStateEvent
                {
                    ut = 400.0,
                    eventType = GameStateEventType.ScienceChanged,
                    key = LedgerOrchestrator.VesselRecoveryReasonKey,
                    valueBefore = 0.0,
                    valueAfter = 12.0
                };
                GameStateStore.AddEvent(ref evt);

                double adjusted = KspStatePatcher.AdjustSciencePatchTargetForPendingRecentScienceEarning(
                    targetScience: 12.0,
                    currentScience: 10f);

                Assert.Equal(12.0, adjusted, 3);
                Assert.DoesNotContain(logLines, l =>
                    l.Contains("[KspStatePatcher]") &&
                    l.Contains("holding forward"));
            }
            finally
            {
                LedgerOrchestrator.NowUtProviderForTesting = null;
            }
        }

        [Fact]
        public void BuildTargetTechIdsForPatch_RewindCutoffUsesPastBaselineOnly()
        {
            var baselines = new List<GameStateBaseline>
            {
                MakeTechBaseline(0.0, "start"),
                MakeTechBaseline(108.97003112793047, "start"),
                MakeTechBaseline(251.32699401860728, "start", "basicRocketry", "engineering101")
            };
            var actions = new List<GameAction>
            {
                new GameAction
                {
                    UT = 124.43003112792739,
                    Type = GameActionType.ScienceSpending,
                    NodeId = "basicRocketry",
                    Affordable = true
                },
                new GameAction
                {
                    UT = 124.43003112792739,
                    Type = GameActionType.ScienceSpending,
                    NodeId = "engineering101",
                    Affordable = true
                }
            };

            var target = KspStatePatcher.BuildTargetTechIdsForPatch(
                baselines,
                actions,
                utCutoff: 49.420000000004322);

            Assert.NotNull(target);
            Assert.Single(target);
            Assert.Contains("start", target);
            Assert.DoesNotContain("basicRocketry", target);
            Assert.DoesNotContain("engineering101", target);
        }

        [Fact]
        public void BuildTargetTechIdsForPatch_CutoffAddsAffordableSpendingsAfterSelectedBaseline()
        {
            var baselines = new List<GameStateBaseline>
            {
                MakeTechBaseline(0.0, "start"),
                MakeTechBaseline(108.97003112793047, "start"),
                MakeTechBaseline(251.32699401860728, "start", "basicRocketry", "engineering101")
            };
            var actions = new List<GameAction>
            {
                new GameAction
                {
                    UT = 124.43003112792739,
                    Type = GameActionType.ScienceSpending,
                    NodeId = "basicRocketry",
                    Affordable = true
                },
                new GameAction
                {
                    UT = 124.43003112792739,
                    Type = GameActionType.ScienceSpending,
                    NodeId = "engineering101",
                    Affordable = true
                },
                new GameAction
                {
                    UT = 140.0,
                    Type = GameActionType.ScienceSpending,
                    NodeId = "futureTech",
                    Affordable = true
                }
            };

            var target = KspStatePatcher.BuildTargetTechIdsForPatch(
                baselines,
                actions,
                utCutoff: 130.0);

            Assert.NotNull(target);
            Assert.Equal(3, target.Count);
            Assert.Contains("start", target);
            Assert.Contains("basicRocketry", target);
            Assert.Contains("engineering101", target);
            Assert.DoesNotContain("futureTech", target);
        }

        [Fact]
        public void BuildTargetTechIdsForPatch_IgnoresUnaffordableScienceSpending()
        {
            var baselines = new List<GameStateBaseline>
            {
                MakeTechBaseline(0.0, "start")
            };
            var actions = new List<GameAction>
            {
                new GameAction
                {
                    UT = 20.0,
                    Type = GameActionType.ScienceSpending,
                    NodeId = "basicRocketry",
                    Affordable = false
                }
            };

            var target = KspStatePatcher.BuildTargetTechIdsForPatch(
                baselines,
                actions,
                utCutoff: 25.0);

            Assert.NotNull(target);
            Assert.Single(target);
            Assert.Contains("start", target);
            Assert.DoesNotContain("basicRocketry", target);
        }

        [Fact]
        public void AddPurchasedPartsForTech_AddsLoadedPartsMatchingTechAndDedups()
        {
            var proto = new ProtoTechNode
            {
                techID = "basicRocketry",
                partsPurchased = new List<AvailablePart>()
            };
            var booster = new AvailablePart { name = "solidBooster.sm", TechRequired = "basicRocketry" };
            var ignored = new AvailablePart { name = "mk1pod.v2", TechRequired = "start" };

            int added = KspStatePatcher.AddPurchasedPartsForTech(
                proto,
                "basicRocketry",
                new[] { booster, ignored, booster });

            Assert.Equal(1, added);
            var purchased = Assert.Single(proto.partsPurchased);
            Assert.Same(booster, purchased);
        }

        private static GameStateBaseline MakeTechBaseline(double ut, params string[] techIds)
        {
            var baseline = new GameStateBaseline { ut = ut };
            baseline.researchedTechIds.AddRange(techIds);
            return baseline;
        }

        // ================================================================
        // #559 review follow-ups: PatchTechTree skip paths + reflection-failure warn
        // ================================================================

        [Fact]
        public void PatchTechTree_NullTarget_LogsVerboseAndSkips()
        {
            // The live rewind-only gate (LedgerOrchestrator) passes null when utCutoff is null,
            // so the "no target tech set supplied" verbose log is the hot no-op path.
            KspStatePatcher.PatchTechTree(null);

            Assert.Contains(logLines, l =>
                l.Contains("[KspStatePatcher]") &&
                l.Contains("PatchTechTree: no target tech set supplied"));
        }

        [Fact]
        public void PatchTechTree_NullResearchAndDevelopmentSingleton_LogsVerboseAndSkips()
        {
            // ResearchAndDevelopment.Instance is null in the xUnit environment, so even a
            // populated target set must short-circuit with the explicit verbose log.
            var target = new HashSet<string>(StringComparer.Ordinal) { "start" };

            KspStatePatcher.PatchTechTree(target);

            Assert.Contains(logLines, l =>
                l.Contains("[KspStatePatcher]") &&
                l.Contains("PatchTechTree: ResearchAndDevelopment.Instance is null"));
        }

        // RENAMED 2026-09-16 (test-quality audit). This cell was called
        // PatchTechTree_IncludesUtCutoffAndBaselineUtInAvailableLog, but the applied-node
        // Info log that carries utCutoff / baselineUt is unreachable headlessly: the
        // null-target return fires first, and deleting those two fields from that Info log
        // left the cell green. What it can prove is the rewind-context OVERLOAD's skip: the
        // context arguments are accepted, the no-target return still wins, and nothing that
        // belongs to the applied-node log is emitted. The Info log's own fields are pinned
        // in-game, where ResearchAndDevelopment.Instance and RnDTechTree exist.
        [Fact]
        public void PatchTechTree_NullTargetWithRewindContext_SkipsBeforeTheAvailableLog()
        {
            KspStatePatcher.PatchTechTree(
                targetTechIds: null,
                utCutoff: 49.42,
                baselineUt: 0.0);

            Assert.Contains(logLines, l =>
                l.Contains("[KspStatePatcher]") &&
                l.Contains("PatchTechTree: no target tech set supplied"));
            Assert.DoesNotContain(logLines, l =>
                l.Contains("[KspStatePatcher]") &&
                l.Contains("PatchTechTree: available="));
            Assert.DoesNotContain(logLines, l => l.Contains("utCutoff="));
        }

        [Fact]
        public void EmitProtoTechNodesReflectionWarnOnce_FiresOncePerSession()
        {
            // ResearchAndDevelopment.Instance is null in xUnit, so GetProtoTechNodesDictionary
            // never reaches the reflection path organically. The emitter is exposed internally
            // so xUnit can assert the one-shot guard directly.
            KspStatePatcher.EmitProtoTechNodesReflectionWarnOnce("xunit-seam first call");
            KspStatePatcher.EmitProtoTechNodesReflectionWarnOnce("xunit-seam second call");
            KspStatePatcher.EmitProtoTechNodesReflectionWarnOnce("xunit-seam third call");

            int warnCount = 0;
            foreach (var line in logLines)
            {
                if (line.Contains("[KspStatePatcher]")
                    && line.Contains("reflection lookup for ResearchAndDevelopment.protoTechNodes failed"))
                {
                    warnCount++;
                }
            }

            Assert.Equal(1, warnCount);
            Assert.Contains(logLines, l =>
                l.Contains("[KspStatePatcher]") &&
                l.Contains("reflection lookup for ResearchAndDevelopment.protoTechNodes failed") &&
                l.Contains("xunit-seam first call"));
            Assert.DoesNotContain(logLines, l =>
                l.Contains("xunit-seam second call"));
            Assert.DoesNotContain(logLines, l =>
                l.Contains("xunit-seam third call"));
        }

        [Fact]
        public void EmitProtoTechNodesReflectionWarnOnce_ResetForTestingClearsOneShotGuard()
        {
            KspStatePatcher.EmitProtoTechNodesReflectionWarnOnce("first session");

            // Second call in the same "session" is suppressed.
            KspStatePatcher.EmitProtoTechNodesReflectionWarnOnce("still first session");

            // After ResetForTesting the guard is cleared so the next emit fires again.
            KspStatePatcher.ResetForTesting();
            KspStatePatcher.EmitProtoTechNodesReflectionWarnOnce("second session");

            int warnCount = 0;
            foreach (var line in logLines)
            {
                if (line.Contains("[KspStatePatcher]")
                    && line.Contains("reflection lookup for ResearchAndDevelopment.protoTechNodes failed"))
                {
                    warnCount++;
                }
            }

            Assert.Equal(2, warnCount);
            Assert.Contains(logLines, l => l.Contains("first session"));
            Assert.DoesNotContain(logLines, l => l.Contains("still first session"));
            Assert.Contains(logLines, l => l.Contains("second session"));
        }

        // ================================================================
        // PatchFunds — null singleton
        // ================================================================

        [Fact]
        public void PatchFunds_NullSingleton_DoesNotCrash()
        {
            var module = new FundsModule();

            KspStatePatcher.PatchFunds(module);

            Assert.Contains(logLines, l =>
                l.Contains("[KspStatePatcher]") && l.Contains("Funding.Instance is null"));
        }

        // ================================================================
        // PatchReputation — null singleton
        // ================================================================

        [Fact]
        public void PatchReputation_NullSingleton_DoesNotCrash()
        {
            var module = new ReputationModule();

            KspStatePatcher.PatchReputation(module);

            Assert.Contains(logLines, l =>
                l.Contains("[KspStatePatcher]") && l.Contains("Reputation.Instance is null"));
        }

        // ================================================================
        // PatchFacilities — null protoUpgradeables
        // ================================================================

        [Fact]
        public void PatchFacilities_NullModule_LogsWarning()
        {
            KspStatePatcher.PatchFacilities(null);

            Assert.Contains(logLines, l =>
                l.Contains("[KspStatePatcher]") && l.Contains("null FacilitiesModule"));
        }

        [Theory]
        [InlineData(0, 0)]
        [InlineData(1, 0)]
        [InlineData(2, 1)]
        [InlineData(3, 2)]
        [InlineData(4, 2)]
        public void ToKspFacilityLevel_ConvertsLedgerTierToSetLevelIndex(
            int ledgerLevel, int expectedKspLevel)
        {
            Assert.Equal(expectedKspLevel, FacilityStatePatcher.ToKspFacilityLevel(ledgerLevel));
        }

        // ================================================================
        // PatchAll — suppression flags
        // ================================================================

        // ================================================================
        // PatchScience — per-subject patching with null singleton
        // ================================================================

        [Fact]
        public void PatchScience_NullSingleton_SkipsPerSubjectPatching()
        {
            // ResearchAndDevelopment.Instance is null in test environment.
            // PatchScience should skip entirely (including per-subject patching) without crashing.
            var module = new ScienceModule();
            module.ProcessAction(new GameAction
            {
                Type = GameActionType.ScienceEarning,
                SubjectId = "crewReport@KerbinSrfLanded",
                ScienceAwarded = 5f,
                SubjectMaxValue = 10f
            });
            module.ProcessAction(new GameAction
            {
                Type = GameActionType.ScienceEarning,
                SubjectId = "temperatureScan@KerbinSrfLanded",
                ScienceAwarded = 8f,
                SubjectMaxValue = 16f
            });

            Assert.Equal(2, module.SubjectCount);

            KspStatePatcher.PatchScience(module);

            // Should log that R&D is null — per-subject patching is not reached
            Assert.Contains(logLines, l =>
                l.Contains("[KspStatePatcher]") && l.Contains("ResearchAndDevelopment.Instance is null"));
        }

        [Fact]
        public void PatchPerSubjectScience_NullModule_LogsWarning()
        {
            KspStatePatcher.PatchPerSubjectScience(null);

            Assert.Contains(logLines, l =>
                l.Contains("[KspStatePatcher]") && l.Contains("null ScienceModule"));
        }

        [Fact]
        public void PatchPerSubjectScience_NullSingleton_SkipsGracefully()
        {
            // ResearchAndDevelopment.Instance is null in test environment
            var module = new ScienceModule();
            module.ProcessAction(new GameAction
            {
                Type = GameActionType.ScienceEarning,
                SubjectId = "test@subject",
                ScienceAwarded = 10f,
                SubjectMaxValue = 50f
            });
            // Past the pre-ledger subject seed gate (PreLedgerSubjectSeedTests pins the gate).
            module.SetPreLedgerSubjectSeed(PreLedgerSubjectSeed.CreateCaptured(null));

            KspStatePatcher.PatchPerSubjectScience(module);

            Assert.Contains(logLines, l =>
                l.Contains("[KspStatePatcher]") && l.Contains("ResearchAndDevelopment.Instance is null"));
        }

        [Fact]
        public void BuildSubjectIdsForPatch_IncludesPreviouslyCommittedStaleSubjects()
        {
            var current = new Dictionary<string, ScienceModule.SubjectState>
            {
                {
                    "current-subject",
                    new ScienceModule.SubjectState { CreditedTotal = 5.0, MaxValue = 10.0 }
                }
            };

            var ids = KspStatePatcher.BuildSubjectIdsForPatch(
                current,
                new[] { "stale-subject", "current-subject" });

            Assert.Equal(2, ids.Count);
            Assert.Contains("current-subject", ids);
            Assert.Contains("stale-subject", ids);
        }

        // ================================================================
        // PatchFacilities — destruction state with no DestructibleBuildings
        // (Full integration testing of Demolish/Repair requires in-game verification
        //  since DestructibleBuilding is a Unity MonoBehaviour unavailable in tests)
        // ================================================================

        [Fact]
        public void PatchFacilities_EmptyProtoUpgradeables_CompletesWithoutCrash()
        {
            // protoUpgradeables is an empty dict in the test environment (not null),
            // so the level loop runs but finds nothing. Destruction patching is suppressed
            // via SuppressUnityCallsForTesting (FindObjectsOfType crashes outside Unity).
            var module = new FacilitiesModule();
            module.ProcessAction(new GameAction
            {
                Type = GameActionType.FacilityDestruction,
                FacilityId = "SpaceCenter/LaunchPad/%.%.%.%"
            });

            Assert.True(module.IsFacilityDestroyed("SpaceCenter/LaunchPad/%.%.%.%"));

            KspStatePatcher.PatchFacilities(module);

            Assert.Contains(logLines, l =>
                l.Contains("[KspStatePatcher]") && l.Contains("SuppressUnityCallsForTesting"));
        }

        // ================================================================
        // Bug #596 (P2 follow-up) — INFO gate: only patched + notFound trigger INFO.
        // skipped-only and empty-totals route through rate-limited Verbose so a
        // steady-state non-empty FacilitiesModule does not flood INFO every recalc.
        // ================================================================

        [Fact]
        public void PatchFacilities_NotFound_LogsInfoSummary()
        {
            // protoUpgradeables is empty in tests, so a tracked facility will
            // hit the notFound branch. notFound > 0 must surface at INFO so
            // missing-facility diagnostics stay visible.
            var module = new FacilitiesModule();
            module.ProcessAction(new GameAction
            {
                Type = GameActionType.FacilityUpgrade,
                FacilityId = "SpaceCenter/LaunchPad",
                ToLevel = 2
            });

            logLines.Clear();
            KspStatePatcher.PatchFacilities(module);

            Assert.Contains(logLines, l =>
                l.Contains("[INFO]") &&
                l.Contains("[KspStatePatcher]") &&
                l.Contains("PatchFacilities: levels patched=") &&
                l.Contains("notFound=1"));
        }

        [Fact]
        public void PatchFacilities_TombstonedDefaultNotFound_RemainsQueuedForRetry()
        {
            var pendingField = typeof(FacilityStatePatcher).GetField(
                "defaultFacilityIdsOnNextPatch",
                BindingFlags.NonPublic | BindingFlags.Static);
            var pending = Assert.IsType<HashSet<string>>(pendingField.GetValue(null));

            FacilityStatePatcher.ForceDefaultFacilitiesForNextPatch(
                new[] { "SpaceCenter/LaunchPad" });
            logLines.Clear();

            KspStatePatcher.PatchFacilities(new FacilitiesModule());

            Assert.Contains("SpaceCenter/LaunchPad", pending);
            Assert.Contains(logLines, l =>
                l.Contains("[INFO]") &&
                l.Contains("[KspStatePatcher]") &&
                l.Contains("PatchFacilities: levels patched=") &&
                l.Contains("notFound=1"));
        }

        [Fact]
        public void PatchFacilities_Empty_DoesNotLogInfo_UsesRateLimitedVerbose()
        {
            // No tracked facilities -> patched=0, skipped=0, notFound=0.
            // Must NOT log at INFO; must hit the rate-limited Verbose
            // "nothing to patch" path.
            var module = new FacilitiesModule();

            logLines.Clear();
            for (int i = 0; i < 50; i++)
                KspStatePatcher.PatchFacilities(module);

            Assert.DoesNotContain(logLines, l =>
                l.Contains("[INFO]") &&
                l.Contains("[KspStatePatcher]") &&
                l.Contains("PatchFacilities: levels patched"));
            Assert.Contains(logLines, l =>
                l.Contains("[KspStatePatcher]") &&
                l.Contains("PatchFacilities: nothing to patch"));
            int emptyLines = logLines.FindAll(l =>
                l.Contains("[KspStatePatcher]") &&
                l.Contains("PatchFacilities: nothing to patch")).Count;
            // Rate-limited to one line per 5s window; 50 immediate calls
            // collapse to one.
            Assert.Equal(1, emptyLines);
        }

        [Fact]
        public void BuildFacilityPatchTargets_PreviouslyPatchedMissingFacilityTargetsDefault()
        {
            var current = new Dictionary<string, FacilitiesModule.FacilityState>
            {
                {
                    "SpaceCenter/MissionControl",
                    new FacilitiesModule.FacilityState { Level = 2, Destroyed = true }
                }
            };

            var targets = FacilityStatePatcher.BuildFacilityPatchTargets(
                current,
                new[] { "SpaceCenter/LaunchPad", "SpaceCenter/MissionControl" });

            Assert.Equal(2, targets.Count);
            Assert.Equal(2, targets["SpaceCenter/MissionControl"].Level);
            Assert.True(targets["SpaceCenter/MissionControl"].Destroyed);
            Assert.Equal(1, targets["SpaceCenter/LaunchPad"].Level);
            Assert.False(targets["SpaceCenter/LaunchPad"].Destroyed);
        }

        [Fact]
        public void BuildFacilityPatchTargets_TombstonedFacilityMissingAfterTombstoneTargetsDefault()
        {
            var current = new Dictionary<string, FacilitiesModule.FacilityState>
            {
                {
                    "SpaceCenter/MissionControl",
                    new FacilitiesModule.FacilityState { Level = 2, Destroyed = false }
                }
            };

            var targets = FacilityStatePatcher.BuildFacilityPatchTargets(
                current,
                previouslyPatchedFacilityIds: null,
                knownFacilityIdsToDefault: new[] { "SpaceCenter/LaunchPad", "SpaceCenter/MissionControl" },
                installLevels: null,
                installDefaultCount: out _);

            Assert.Equal(2, targets.Count);
            Assert.Equal(2, targets["SpaceCenter/MissionControl"].Level);
            Assert.False(targets["SpaceCenter/MissionControl"].Destroyed);
            Assert.Equal(1, targets["SpaceCenter/LaunchPad"].Level);
            Assert.False(targets["SpaceCenter/LaunchPad"].Destroyed);
        }

        // The two pins above keep level 1 for a facility the install reading does not name
        // (no install levels passed): a new career's earliest baseline holds level 1 for
        // every facility, and a baseline captured where no facility was loaded names none,
        // so level 1 stays the default there. The cases below cover a career Parsek joined
        // mid-way, where the default is the level the facility had at the install.

        [Fact]
        public void BuildFacilityPatchTargets_PreviouslyPatchedMissingFacility_DefaultsToInstallLevel()
        {
            var install = new Dictionary<string, int>
            {
                { "SpaceCenter/LaunchPad", 2 },
                { "SpaceCenter/MissionControl", 3 }
            };

            int installDefaults;
            var targets = FacilityStatePatcher.BuildFacilityPatchTargets(
                currentFacilities: null,
                previouslyPatchedFacilityIds: new[] { "SpaceCenter/LaunchPad", "SpaceCenter/Runway" },
                knownFacilityIdsToDefault: null,
                installLevels: install,
                installDefaultCount: out installDefaults);

            Assert.Equal(2, targets.Count);
            Assert.Equal(2, targets["SpaceCenter/LaunchPad"].Level);
            Assert.False(targets["SpaceCenter/LaunchPad"].Destroyed);
            // Not in the install reading: today's default.
            Assert.Equal(1, targets["SpaceCenter/Runway"].Level);
            Assert.Equal(1, installDefaults);
        }

        [Fact]
        public void BuildFacilityPatchTargets_TombstonedFacility_DefaultsToInstallLevel_WalkStateWins()
        {
            var install = new Dictionary<string, int>
            {
                { "SpaceCenter/LaunchPad", 2 },
                { "SpaceCenter/MissionControl", 2 }
            };
            var current = new Dictionary<string, FacilitiesModule.FacilityState>
            {
                {
                    "SpaceCenter/MissionControl",
                    new FacilitiesModule.FacilityState { Level = 3, Destroyed = false }
                }
            };

            int installDefaults;
            var targets = FacilityStatePatcher.BuildFacilityPatchTargets(
                current,
                previouslyPatchedFacilityIds: null,
                knownFacilityIdsToDefault: new[] { "SpaceCenter/LaunchPad", "SpaceCenter/MissionControl" },
                installLevels: install,
                installDefaultCount: out installDefaults);

            Assert.Equal(2, targets["SpaceCenter/LaunchPad"].Level);
            Assert.Equal(3, targets["SpaceCenter/MissionControl"].Level);
            Assert.Equal(1, installDefaults);
        }

        [Fact]
        public void ResolveDefaultFacilityLevel_ClampsAndFallsBack()
        {
            var install = new Dictionary<string, int> { { "A", 7 }, { "B", 0 }, { "C", 2 } };
            bool fromInstall;
            Assert.Equal(3, FacilityStatePatcher.ResolveDefaultFacilityLevel("A", install, out fromInstall));
            Assert.True(fromInstall);
            Assert.Equal(1, FacilityStatePatcher.ResolveDefaultFacilityLevel("B", install, out fromInstall));
            Assert.Equal(2, FacilityStatePatcher.ResolveDefaultFacilityLevel("C", install, out fromInstall));
            Assert.Equal(1, FacilityStatePatcher.ResolveDefaultFacilityLevel("D", install, out fromInstall));
            Assert.False(fromInstall);
            Assert.Equal(1, FacilityStatePatcher.ResolveDefaultFacilityLevel("A", null, out fromInstall));
            Assert.False(fromInstall);
        }

        [Fact]
        public void MidCareerInstall_UpgradeRowCutOff_PatchTargetIsInstallLevelNotLevelOne()
        {
            // Install: Launch Pad at level 2 (norm 0.5), Mission Control at level 1. After the
            // install the player upgrades the pad 2 -> 3 at UT 500. A walk cut before that
            // row (a rewind) holds no pad state, so the pad defaults: to 2, its install level.
            var installBaseline = new GameStateBaseline { ut = 100.0 };
            installBaseline.facilityLevels["SpaceCenter/LaunchPad"] = 0.5f;
            installBaseline.facilityLevels["SpaceCenter/MissionControl"] = 0f;
            var laterBaseline = new GameStateBaseline { ut = 900.0 };
            laterBaseline.facilityLevels["SpaceCenter/LaunchPad"] = 1f;
            GameStateStore.AddBaseline(laterBaseline);
            GameStateStore.AddBaseline(installBaseline);

            LedgerOrchestrator.Initialize();
            LedgerOrchestrator.ApplyFacilityInstallLevels();
            var module = LedgerOrchestrator.Facilities;
            module.Reset();
            var row = new GameAction
            {
                UT = 500.0,
                Type = GameActionType.FacilityUpgrade,
                FacilityId = "SpaceCenter/LaunchPad",
                ToLevel = 3
            };

            Assert.Contains(logLines, l => l.Contains("FacilityInstallLevels: 2 facility level(s)")
                && l.Contains("1 above level 1"));

            // Full walk: the row applies, from the install level.
            logLines.Clear();
            module.ProcessAction(row);
            Assert.Equal(3, module.GetFacilityLevel("SpaceCenter/LaunchPad"));
            Assert.Contains(logLines, l => l.Contains("[Facilities]")
                && l.Contains("facility=SpaceCenter/LaunchPad") && l.Contains("fromLevel=2"));

            // Cutoff walk before the row: nothing walked, the patch defaults to the install level.
            module.Reset();
            int installDefaults;
            var targets = FacilityStatePatcher.BuildFacilityPatchTargets(
                module.GetAllFacilities(),
                previouslyPatchedFacilityIds: new[] { "SpaceCenter/LaunchPad" },
                knownFacilityIdsToDefault: null,
                installLevels: module.GetInstallLevels(),
                installDefaultCount: out installDefaults);
            Assert.Equal(2, targets["SpaceCenter/LaunchPad"].Level);
            Assert.Equal(2, module.GetFacilityLevel("SpaceCenter/LaunchPad"));
        }

        [Fact]
        public void PatchDestructionState_HeadlessUnityFindObjectsUnavailable_SkipsWithoutThrow()
        {
            KspStatePatcher.SuppressUnityCallsForTesting = false;
            var facilities = new Dictionary<string, bool>
            {
                { "SpaceCenter/LaunchPad/Facility/mainBuilding", true }
            };

            var ex = Record.Exception(() =>
                FacilityStatePatcher.PatchDestructionState(facilities, 100.0));

            Assert.Null(ex);
            Assert.Contains(logLines, l =>
                l.Contains("[KspStatePatcher]")
                && (l.Contains("FindObjectsOfType unavailable")
                    || l.Contains("no DestructibleBuilding objects found")));
        }

        [Fact]
        public void ResetPatchHistoryForSaveChange_ClearsStaticFacilityHistory()
        {
            var field = typeof(FacilityStatePatcher).GetField(
                "lastPatchedFacilityIds",
                BindingFlags.NonPublic | BindingFlags.Static);
            var history = Assert.IsType<HashSet<string>>(field.GetValue(null));
            history.Add("SpaceCenter/LaunchPad");
            FacilityStatePatcher.ForceDefaultFacilitiesForNextPatch(
                new[] { "SpaceCenter/LaunchPad" });

            FacilityStatePatcher.ResetPatchHistoryForSaveChange("save-a");
            Assert.Single(history);

            FacilityStatePatcher.ResetPatchHistoryForSaveChange("save-b");

            Assert.Empty(history);
            Assert.Contains(logLines, l =>
                l.Contains("[KspStatePatcher]")
                && l.Contains("cleared facility patch history after save change")
                && l.Contains("previous=1"));
        }

        [Fact]
        public void ResetPatchHistoryForSaveChange_PreservesPendingDefaultsForCurrentSave()
        {
            var pendingField = typeof(FacilityStatePatcher).GetField(
                "defaultFacilityIdsOnNextPatch",
                BindingFlags.NonPublic | BindingFlags.Static);
            var pending = Assert.IsType<HashSet<string>>(pendingField.GetValue(null));

            FacilityStatePatcher.ResetPatchHistoryForSaveChange("old-save");
            FacilityStatePatcher.ForceDefaultFacilitiesForNextPatch(
                new[] { "SpaceCenter/LaunchPad" });

            FacilityStatePatcher.ResetPatchHistoryForSaveChange("");

            Assert.Contains("SpaceCenter/LaunchPad", pending);
            Assert.Contains(logLines, l =>
                l.Contains("[KspStatePatcher]")
                && l.Contains("preservedPendingDefaults=True"));
        }

        [Fact]
        public void ForceDefaultFacilitiesForNextPatch_ClearsStaleSavePendingDefaultsBeforeAdding()
        {
            var pendingField = typeof(FacilityStatePatcher).GetField(
                "defaultFacilityIdsOnNextPatch",
                BindingFlags.NonPublic | BindingFlags.Static);
            var saveField = typeof(FacilityStatePatcher).GetField(
                "defaultFacilityIdsSaveFolder",
                BindingFlags.NonPublic | BindingFlags.Static);
            var pending = Assert.IsType<HashSet<string>>(pendingField.GetValue(null));
            pending.Add("SpaceCenter/LaunchPad");
            saveField.SetValue(null, "old-save");

            FacilityStatePatcher.ForceDefaultFacilitiesForNextPatch(
                new[] { "SpaceCenter/Runway" });

            Assert.DoesNotContain("SpaceCenter/LaunchPad", pending);
            Assert.Contains("SpaceCenter/Runway", pending);
            Assert.Equal("", saveField.GetValue(null));
            Assert.Contains(logLines, l =>
                l.Contains("[KspStatePatcher]")
                && l.Contains("cleared 1 stale pending default target"));
        }

        [Fact]
        public void ForceDefaultFacilitiesForNextPatch_RestampsSameIdAfterSaveChange()
        {
            var pendingField = typeof(FacilityStatePatcher).GetField(
                "defaultFacilityIdsOnNextPatch",
                BindingFlags.NonPublic | BindingFlags.Static);
            var saveField = typeof(FacilityStatePatcher).GetField(
                "defaultFacilityIdsSaveFolder",
                BindingFlags.NonPublic | BindingFlags.Static);
            var pending = Assert.IsType<HashSet<string>>(pendingField.GetValue(null));
            pending.Add("SpaceCenter/LaunchPad");
            saveField.SetValue(null, "old-save");

            FacilityStatePatcher.ForceDefaultFacilitiesForNextPatch(
                new[] { "SpaceCenter/LaunchPad" });

            Assert.Single(pending);
            Assert.Contains("SpaceCenter/LaunchPad", pending);
            Assert.Equal("", saveField.GetValue(null));
        }

        // Note: the skipped-only branch (patchedCount==0 && notFoundCount==0
        // && skippedCount>0) requires real KSP UpgradeableFacility refs in
        // ScenarioUpgradeableFacilities.protoUpgradeables, which are not
        // wireable in the headless xUnit environment. That path is exercised
        // in-game by a steady-state non-empty FacilitiesModule recalc loop
        // — bug #596's playtest log captured the original symptom and the
        // post-fix verification (no INFO summary) belongs in the next
        // playtest validation rather than an xUnit canary.

        // ================================================================
        // PatchAll — suppression flags
        // ================================================================

        // RENAMED 2026-09-16 (test-quality audit): the cell reads both flags only BEFORE and
        // AFTER PatchAll, so the "Sets" half was never witnessed - a PatchAll that suppressed
        // nothing passed. The set-at-entry half is pinned by
        // SuppressionGuard_ResourcesAndReplay_SetsBothFlagsInsideTheScope below, which is the
        // guard PatchAll's using statement opens.
        [Fact]
        public void PatchAll_RestoresSuppressionFlags()
        {
            // Verify flags are clean before
            Assert.False(GameStateRecorder.SuppressResourceEvents);
            Assert.False(GameStateRecorder.IsReplayingActions);

            var science = new ScienceModule();
            var funds = new FundsModule();
            var reputation = new ReputationModule();
            var milestones = new MilestonesModule();
            var facilities = new FacilitiesModule();

            KspStatePatcher.PatchAll(science, funds, reputation, milestones, facilities);

            // Flags must be restored after PatchAll
            Assert.False(GameStateRecorder.SuppressResourceEvents);
            Assert.False(GameStateRecorder.IsReplayingActions);

            // Should have logged completion
            Assert.Contains(logLines, l =>
                l.Contains("[KspStatePatcher]") && l.Contains("PatchAll complete"));
        }

        // The other half: the flags are actually SET for the duration of the scope. PatchAll
        // opens exactly this guard, so deleting either assignment reds here instead of
        // shipping a patch pass that re-enters the recorder through its own writes.
        [Fact]
        public void SuppressionGuard_ResourcesAndReplay_SetsBothFlagsInsideTheScope()
        {
            Assert.False(GameStateRecorder.SuppressResourceEvents);
            Assert.False(GameStateRecorder.IsReplayingActions);

            using (SuppressionGuard.ResourcesAndReplay())
            {
                Assert.True(GameStateRecorder.SuppressResourceEvents);
                Assert.True(GameStateRecorder.IsReplayingActions);
            }

            Assert.False(GameStateRecorder.SuppressResourceEvents);
            Assert.False(GameStateRecorder.IsReplayingActions);
        }

        // ================================================================
        // PatchAll / ApplyRecalculatedStateToKsp - per-step isolation
        // ================================================================

        [Fact]
        public void RunPatchStep_LogsAThrowWithTheStepName_AndReturnsFalse()
        {
            var failed = new List<string>();
            bool ran = false;

            Assert.True(KspStatePatcher.RunPatchStep("KspStatePatcher", "ok-step", failed, () => ran = true));
            Assert.False(KspStatePatcher.RunPatchStep("KspStatePatcher", "bad-step", failed,
                () => throw new InvalidOperationException("boom")));

            Assert.True(ran);
            Assert.Equal(new[] { "bad-step" }, failed.ToArray());
            Assert.Contains(logLines, l => l.Contains("[WARN][KspStatePatcher]")
                && l.Contains("Patch step 'bad-step' threw InvalidOperationException: boom; continuing with the next step"));
            Assert.DoesNotContain(logLines, l => l.Contains("'ok-step'"));
        }

        // catches: one step that throws aborting PatchAll, which left facilities, milestones,
        // contracts and strategies unpatched for the session (a half-patched stock state).
        [Fact]
        public void PatchAll_APoolsStepThatThrows_StillPatchesEveryLaterStep()
        {
            var reached = new List<string>();
            KspStatePatcher.PatchStepFaultForTesting = step =>
            {
                reached.Add(step);
                if (step == "pools") throw new InvalidOperationException("injected pools fault");
            };

            KspStatePatcher.PatchAll(new ScienceModule(), new FundsModule(), new ReputationModule(),
                new MilestonesModule(), new FacilitiesModule());

            Assert.Equal(new[] { "readback-guard", "pools", "facilities", "milestones", "contracts" }, reached.ToArray());
            Assert.Contains(logLines, l => l.Contains("[WARN][KspStatePatcher]")
                && l.Contains("Patch step 'pools' threw InvalidOperationException: injected pools fault"));
            Assert.Contains(logLines, l => l.Contains("[WARN][KspStatePatcher]")
                && l.Contains("PatchAll finished with 1 failed step(s): [pools]"));
            Assert.Contains(logLines, l => l.Contains("[KspStatePatcher]") && l.Contains("PatchAll complete"));
            // The pools body never ran; the suppression scope still closed.
            Assert.DoesNotContain(logLines, l => l.Contains("PatchFunds: Funding.Instance is null"));
            Assert.False(GameStateRecorder.SuppressResourceEvents);
            Assert.False(GameStateRecorder.IsReplayingActions);
        }

        [Fact]
        public void PatchAll_AFacilitiesStepThatThrows_KeepsThePoolsItAlreadyPatched()
        {
            KspStatePatcher.PatchStepFaultForTesting = step =>
            {
                if (step == "facilities") throw new InvalidOperationException("injected facilities fault");
            };

            KspStatePatcher.PatchAll(new ScienceModule(), new FundsModule(), new ReputationModule(),
                new MilestonesModule(), new FacilitiesModule());

            Assert.Contains(logLines, l => l.Contains("PatchFunds: Funding.Instance is null"));
            Assert.Contains(logLines, l => l.Contains("[WARN][KspStatePatcher]")
                && l.Contains("PatchAll finished with 1 failed step(s): [facilities]"));
        }

        [Fact]
        public void PatchAll_AContractsStepThatThrowsBeforeItsClock_SkipsStrategiesWithAWarn()
        {
            var reached = new List<string>();
            KspStatePatcher.PatchStepFaultForTesting = step =>
            {
                reached.Add(step);
                if (step == "contracts") throw new InvalidOperationException("injected contracts fault");
            };

            KspStatePatcher.PatchAll(new ScienceModule(), new FundsModule(), new ReputationModule(),
                new MilestonesModule(), new FacilitiesModule(), strategies: new StrategiesModule());

            Assert.DoesNotContain("strategies", reached);
            Assert.Contains(logLines, l => l.Contains("[WARN][KspStatePatcher]")
                && l.Contains("strategies patch skipped: the committed-row clock did not resolve"));
        }

        // catches: a throw in the first stock write of a recalculation (the roster) skipping the
        // pools, facilities, milestones, contracts and the hire / rescue / dismissal passes.
        [Fact]
        public void RecalculateAndPatch_ARosterStepThatThrows_StillRunsEveryLaterStep()
        {
            LedgerOrchestrator.Initialize();
            var reached = new List<string>();
            KspStatePatcher.PatchStepFaultForTesting = step =>
            {
                reached.Add(step);
                if (step == "roster") throw new InvalidOperationException("injected roster fault");
            };

            LedgerOrchestrator.RecalculateAndPatch();

            Assert.Contains("patch-all", reached);
            Assert.Contains("pools", reached);
            Assert.Contains("hires", reached);
            Assert.Contains("rescues", reached);
            Assert.Contains("dismissals", reached);
            Assert.True(reached.IndexOf("roster") < reached.IndexOf("patch-all"));
            Assert.Contains(logLines, l => l.Contains("[WARN][LedgerOrchestrator]")
                && l.Contains("Patch step 'roster' threw InvalidOperationException: injected roster fault"));
            Assert.Contains(logLines, l => l.Contains("[WARN][LedgerOrchestrator]")
                && l.Contains("RecalculateAndPatch: 1 stock patch step(s) failed: [roster]"));
            Assert.Contains(logLines, l => l.Contains("[KspStatePatcher]") && l.Contains("PatchAll complete"));
        }

        [Fact]
        public void PatchAll_RepeatedSandboxNoop_LogsStableSkipsOnce()
        {
            var science = new ScienceModule();
            var funds = new FundsModule();
            var reputation = new ReputationModule();
            var milestones = new MilestonesModule();
            var facilities = new FacilitiesModule();

            KspStatePatcher.PatchAll(science, funds, reputation, milestones, facilities);
            KspStatePatcher.PatchAll(science, funds, reputation, milestones, facilities);

            Assert.Equal(1, CountLogs("[KspStatePatcher]", "PatchTechTree: no target tech set supplied"));
            Assert.Equal(1, CountLogs("[KspStatePatcher]", "PatchFunds: Funding.Instance is null"));
            Assert.Equal(1, CountLogs("[KspStatePatcher]", "PatchAll complete"));
        }

        // ================================================================
        // #455 — IsRepeatableRecordType type pre-filter + missing-stock-field WARN silence
        //
        // Before the fix, PatchRepeatableRecordNode probed reflection for record/
        // rewardThreshold/rewardInterval on every ProgressNode and WARN'd when any
        // were missing. For the 392 per-body one-shots (Bop/Orbit, Dres/Flight, …)
        // none of those fields exist, producing 3,136 WARN lines in a single playtest
        // and short-circuiting the one-shot patch path. The pre-filter distinguishes
        // "not a record subclass" (return false silently, let the one-shot path run)
        // from "is a record subclass but missing stock fields" (keep the WARN).
        // ================================================================

        /// <summary>
        /// Synthetic stand-ins for KSPAchievements.RecordsAltitude/Depth/Speed/Distance.
        /// The production code only treats the exact stock full names as repeatable record
        /// types, but <see cref="KspStatePatcher.SuppressUnityCallsForTesting"/> enables a
        /// simple-name fallback so xUnit can still exercise the malformed-record WARN branch.
        /// None of these fakes carry the stock <c>record</c>/<c>rewardThreshold</c>/
        /// <c>rewardInterval</c> fields.
        /// </summary>
        private class RecordsAltitude : ProgressNode
        {
            public RecordsAltitude() : base("RecordsAltitude", startReached: false) { }
        }
        private class RecordsDepth : ProgressNode
        {
            public RecordsDepth() : base("RecordsDepth", startReached: false) { }
        }
        private class RecordsSpeed : ProgressNode
        {
            public RecordsSpeed() : base("RecordsSpeed", startReached: false) { }
        }
        private class RecordsDistance : ProgressNode
        {
            public RecordsDistance() : base("RecordsDistance", startReached: false) { }
        }

        /// <summary>
        /// Stand-in for one-shot per-body nodes (Orbit, Landing, Flyby, Flight, …).
        /// Any class name other than the four <c>Records*</c> names must drop out of
        /// the repeatable-record branch.
        /// </summary>
        private class OrbitNode : ProgressNode
        {
            public OrbitNode() : base("Orbit", startReached: false) { }
        }
        private class FlightNode : ProgressNode
        {
            public FlightNode() : base("Flight", startReached: false) { }
        }

        [Fact]
        public void IsRepeatableRecordType_NullNode_ReturnsFalse()
        {
            Assert.False(KspStatePatcher.IsRepeatableRecordType(null));
        }

        [Fact]
        public void IsRepeatableRecordType_RecordsSubclasses_ReturnTrue()
        {
            Assert.True(KspStatePatcher.IsRepeatableRecordType(new KSPAchievements.RecordsAltitude()));
            Assert.True(KspStatePatcher.IsRepeatableRecordType(new KSPAchievements.RecordsDepth()));
            Assert.True(KspStatePatcher.IsRepeatableRecordType(new KSPAchievements.RecordsSpeed()));
            Assert.True(KspStatePatcher.IsRepeatableRecordType(new KSPAchievements.RecordsDistance()));
        }

        [Fact]
        public void IsRepeatableRecordType_OneShotSubclasses_ReturnFalse()
        {
            Assert.False(KspStatePatcher.IsRepeatableRecordType(new OrbitNode()));
            Assert.False(KspStatePatcher.IsRepeatableRecordType(new FlightNode()));
        }

        [Fact]
        public void IsRepeatableRecordType_NameCollisionOutsideTestMode_ReturnsFalse()
        {
            KspStatePatcher.SuppressUnityCallsForTesting = false;

            Assert.False(KspStatePatcher.IsRepeatableRecordType(new RecordsAltitude()));
        }

        [Fact]
        public void PatchRepeatableRecordNode_NonRecordType_ReturnsFalseAndDoesNotWarn()
        {
            // The playtest log signature was 3,136 copies of:
            //   [Parsek][WARN][KspStatePatcher] PatchMilestones: repeatable node 'Bop/Orbit' is missing stock record fields (…) — skipping
            // After the fix the WARN must be gone AND the caller's one-shot path must
            // get a chance to run, which requires the function to return false (not true).
            var reachedField = typeof(ProgressNode).GetField("reached",
                System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
            var completeField = typeof(ProgressNode).GetField("complete",
                System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
            Assert.NotNull(reachedField);
            Assert.NotNull(completeField);

            var node = new OrbitNode();
            bool recognized = KspStatePatcher.PatchRepeatableRecordNode(
                node, effectiveCount: 0, qualifiedId: "Bop/Orbit",
                reachedField, completeField,
                authoritativeRepeatableRecordState: false,
                out bool changed);

            Assert.False(recognized); // falls through to one-shot branch in PatchProgressNodeTree
            Assert.False(changed);
            Assert.DoesNotContain(logLines, l =>
                l.Contains("[KspStatePatcher]") && l.Contains("is missing stock record fields"));
        }

        [Fact]
        public void PatchRepeatableRecordNode_RecordsSubclassWithoutStockFields_StillWarns()
        {
            // The WARN must survive for genuinely-record types that drift away from
            // the stock API — that is a real structural change and should page someone.
            // Our synthetic RecordsAltitude has the matching class name but no stock
            // record/rewardThreshold/rewardInterval fields, so the reflection-miss
            // branch is reachable without a live KSP runtime.
            var reachedField = typeof(ProgressNode).GetField("reached",
                System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
            var completeField = typeof(ProgressNode).GetField("complete",
                System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
            Assert.NotNull(reachedField);
            Assert.NotNull(completeField);

            var node = new RecordsAltitude();
            bool recognized = KspStatePatcher.PatchRepeatableRecordNode(
                node, effectiveCount: 0, qualifiedId: "RecordsAltitude",
                reachedField, completeField,
                authoritativeRepeatableRecordState: false,
                out bool changed);

            // Genuine "recognized-but-malformed" case: true so the caller counts it as
            // handled, but the WARN must still fire as a structural-change alarm.
            Assert.True(recognized);
            Assert.False(changed);
            Assert.Contains(logLines, l =>
                l.Contains("[KspStatePatcher]")
                && l.Contains("RecordsAltitude")
                && l.Contains("is missing stock record fields"));
        }

        // ================================================================
        // Audit gaps 1-3: changed-identity sampling at the Info apply boundary
        // ================================================================

        [Fact]
        public void ComposeBoundedIdentitySample_NullOrEmpty_ReturnsEmptyString()
        {
            // LOAD-BEARING no-spam contract: a null/empty changed list must append
            // NOTHING so steady-state Info lines stay byte-identical. Empty string,
            // never "[]".
            Assert.Equal(string.Empty,
                KspStatePatcher.ComposeBoundedIdentitySample(null, 10));
            Assert.Equal(string.Empty,
                KspStatePatcher.ComposeBoundedIdentitySample(new List<string>(), 10));
        }

        [Fact]
        public void ComposeBoundedIdentitySample_UnderCap_AllEntriesNoMoreSuffix()
        {
            var entries = new List<string> { "alpha", "bravo", "charlie" };

            string sample = KspStatePatcher.ComposeBoundedIdentitySample(entries, 10);

            // All three present; no overflow marker because count <= cap.
            Assert.Contains("alpha", sample);
            Assert.Contains("bravo", sample);
            Assert.Contains("charlie", sample);
            Assert.DoesNotContain("more", sample);
            Assert.Equal("alpha, bravo, charlie", sample);
        }

        [Fact]
        public void ComposeBoundedIdentitySample_OverCap_FirstNThenSingleMoreSuffix()
        {
            var entries = new List<string>();
            for (int i = 0; i < 13; i++)
                entries.Add("id" + i.ToString());

            string sample = KspStatePatcher.ComposeBoundedIdentitySample(entries, 10);

            // First cap entries present, the rest absent, exactly one "(+3 more)".
            Assert.Contains("id0", sample);
            Assert.Contains("id9", sample);
            Assert.DoesNotContain("id10", sample);
            Assert.DoesNotContain("id12", sample);
            Assert.Contains("(+3 more)", sample);
            // Exactly one overflow marker (no double-append).
            int markerCount = CountOccurrences(sample, "more)");
            Assert.Equal(1, markerCount);
        }

        [Fact]
        public void ComposeBoundedIdentitySample_ScienceIdentityShape_PreservesOldToNew()
        {
            // GAP 1 shape: subjectId:old->new survives the formatter verbatim, with
            // invariant-culture round-trip floats.
            float oldScience = 124.8f;
            float newScience = 1.0f;
            var entries = new List<string>
            {
                $"surfaceSampleMinmus:{oldScience.ToString("R", System.Globalization.CultureInfo.InvariantCulture)}->" +
                $"{newScience.ToString("R", System.Globalization.CultureInfo.InvariantCulture)}"
            };

            string sample = KspStatePatcher.ComposeBoundedIdentitySample(entries, 10);

            Assert.Contains("surfaceSampleMinmus", sample);
            Assert.Contains("->", sample);
            // The drawdown-corruption shape (124.8 -> 1.0) must be readable. 1.0f
            // round-trips as "1" under "R"/InvariantCulture, so the new value reads "->1".
            Assert.Contains("124.8", sample);
            Assert.Contains("124.8->1", sample);
        }

        [Fact]
        public void DescribeRemovedContractIdentities_CurrentBeforeFinished_AllGuidsPresent()
        {
            // GAP 3 end-to-end: derive removed identities from two key sets and pass them
            // through the formatter. Assert membership + current-category-before-finished
            // ordering, NOT intra-HashSet ordering (the sets are HashSet-sourced).
            var currentGuid = Guid.Parse("11111111-1111-1111-1111-111111111111");
            var finishedGuid = Guid.Parse("22222222-2222-2222-2222-222222222222");
            var currentKeys = new HashSet<KspStatePatcher.ContractRemovalKey>
            {
                new KspStatePatcher.ContractRemovalKey
                {
                    Id = currentGuid, State = Contract.State.Active
                }
            };
            var finishedKeys = new HashSet<KspStatePatcher.ContractRemovalKey>
            {
                new KspStatePatcher.ContractRemovalKey
                {
                    Id = finishedGuid, State = Contract.State.Completed
                }
            };

            var ids = KspStatePatcher.DescribeRemovedContractIdentities(currentKeys, finishedKeys);
            string sample = KspStatePatcher.ComposeBoundedIdentitySample(ids, 10);

            Assert.Contains(currentGuid.ToString(), sample);
            Assert.Contains(finishedGuid.ToString(), sample);
            // Current-set keys are emitted before finished-set keys.
            Assert.True(
                sample.IndexOf(currentGuid.ToString(), StringComparison.Ordinal)
                    < sample.IndexOf(finishedGuid.ToString(), StringComparison.Ordinal),
                "current-set removal id must precede finished-set removal id");
        }

        [Fact]
        public void DescribeRemovedContractIdentities_OverCap_EmitsMoreSuffix()
        {
            // GAP 3 over-cap safety: >cap removal keys must not blow up the Info line.
            var currentKeys = new HashSet<KspStatePatcher.ContractRemovalKey>();
            for (int i = 0; i < 13; i++)
            {
                currentKeys.Add(new KspStatePatcher.ContractRemovalKey
                {
                    Id = Guid.NewGuid(), State = Contract.State.Active
                });
            }

            var ids = KspStatePatcher.DescribeRemovedContractIdentities(
                currentKeys, new HashSet<KspStatePatcher.ContractRemovalKey>());
            string sample = KspStatePatcher.ComposeBoundedIdentitySample(ids, 10);

            Assert.Equal(13, ids.Count);
            Assert.Contains("(+3 more)", sample);
        }

        private static int CountOccurrences(string haystack, string needle)
        {
            int count = 0;
            int index = 0;
            while ((index = haystack.IndexOf(needle, index, StringComparison.Ordinal)) >= 0)
            {
                count++;
                index += needle.Length;
            }

            return count;
        }

        // PatchAll is a pure delegation list, and every patcher no-ops on its null KSP
        // singleton with a DISTINCT skip line - which makes one headless call a witness
        // for the whole list. Dropping any one delegation (the milestones call in
        // particular, which no other unit cell observes) silently stops patching that
        // subsystem after a rewind while the recalc reports success.
        [Fact]
        public void PatchAll_InvokesEveryPatcher_DistinctSandboxSkipLines()
        {
            var science = new ScienceModule();
            var funds = new FundsModule();
            var reputation = new ReputationModule();
            var milestones = new MilestonesModule();
            var facilities = new FacilitiesModule();
            var contracts = new ContractsModule();
            // A captured (empty) pre-ledger progress seed, so the milestones patch reaches
            // its singleton check instead of stopping at the not-yet-captured guard.
            milestones.SetPreLedgerProgressSeed(PreLedgerProgressSeed.CreateCaptured(null, null));

            KspStatePatcher.PatchAll(science, funds, reputation, milestones, facilities, contracts);

            Assert.Equal(1, CountLogs("[KspStatePatcher]", "PatchScience: ResearchAndDevelopment.Instance is null"));
            Assert.Equal(1, CountLogs("[KspStatePatcher]", "PatchTechTree: no target tech set supplied"));
            Assert.Equal(1, CountLogs("[KspStatePatcher]", "PatchFunds: Funding.Instance is null"));
            Assert.Equal(1, CountLogs("[KspStatePatcher]", "PatchReputation: Reputation.Instance is null"));
            Assert.Contains(logLines, l =>
                l.Contains("PatchFacilities: protoUpgradeables is null")
                || l.Contains("PatchFacilities: nothing to patch"));
            Assert.Contains(logLines, l => l.Contains("PatchMilestones: ProgressTracking.Instance is null"));
            Assert.Contains(logLines, l => l.Contains("PatchContracts: ContractSystem.Instance is null"));
            Assert.Equal(1, CountLogs("[KspStatePatcher]", "PatchAll complete"));
        }
    }
}
