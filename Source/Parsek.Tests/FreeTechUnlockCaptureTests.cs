using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using Parsek.Patches;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// FREE-TECH-NODE-LOST-AFTER-REWIND: stock <c>ResearchAndDevelopment.UnlockProtoTechNode</c>
    /// (a point-of-interest tech gift, the debug menu) unlocks a node for free and fires no
    /// OnTechnologyResearched, so the node had no ledger row and the first tech patch whose
    /// baseline lacked it (every one after a Rewind-to-Launch pruned the commit baseline)
    /// re-locked it for good. These cells cover the patch's pure capture decision, the
    /// recorder's capture core (KSC forward, flight tag, replay suppression), the converter
    /// round trip, the walk (a free row charges nothing; a repeat is a no-op, not a refund)
    /// and the headline regression through the real capture door.
    /// </summary>
    [Collection("Sequential")]
    public class FreeTechUnlockCaptureTests : IDisposable
    {
        private readonly RecalculationModuleSet modules = new RecalculationModuleSet();

        private const string GiftTech = "advRocketry";
        private const string StartTech = "start";
        private readonly List<string> logLines = new List<string>();

        public FreeTechUnlockCaptureTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            GameStateStore.SuppressLogging = true;
            RecordingStore.SuppressLogging = true;
            GameStateStore.ResetForTesting();
            MilestoneStore.ResetForTesting();
            RecordingStore.ResetForTesting();
            GameStateRecorder.ResetForTesting();
            LedgerOrchestrator.ResetForTesting();
            PostWalkActionReconciler.SetResourceTrackingAvailabilityForTesting(true, true, true);
            KspStatePatcher.SuppressUnityCallsForTesting = true;
            FreeTechUnlockCapturePatch.ResetForTesting();
            EffectiveState.ResetCachesForTesting();
            ParsekScenario.ResetInstanceForTesting();
        }

        public void Dispose()
        {
            FreeTechUnlockCapturePatch.ResetForTesting();
            EffectiveState.ResetCachesForTesting();
            ParsekScenario.ResetInstanceForTesting();
            KspStatePatcher.ResetForTesting();
            LedgerOrchestrator.ResetForTesting();
            GameStateRecorder.ResetForTesting();
            RecordingStore.ResetForTesting();
            MilestoneStore.ResetForTesting();
            GameStateStore.ResetForTesting();
            ParsekLog.ResetTestOverrides();
        }

        private static List<GameStateEvent> TechEvents()
        {
            return GameStateStore.Events.Where(e => e.eventType == GameStateEventType.TechResearched).ToList();
        }

        private static List<GameAction> TechRows()
        {
            return Ledger.Actions.Where(a => a.Type == GameActionType.ScienceSpending).ToList();
        }

        // ================================================================
        // The patch's capture decision
        // ================================================================

        // catches: a node the career already held being filed again (CheatTechnology runs over
        // every tree node), and Parsek's own replay being captured as a player unlock.
        [Theory]
        [InlineData(GiftTech, false, true, false, null)]
        [InlineData(GiftTech, true, true, false, FreeTechUnlockCapturePatch.SkipAlreadyAvailable)]
        [InlineData(GiftTech, false, false, false, FreeTechUnlockCapturePatch.SkipNotAvailableAfter)]
        [InlineData(GiftTech, false, true, true, FreeTechUnlockCapturePatch.SkipReplaying)]
        [InlineData(null, false, true, false, FreeTechUnlockCapturePatch.SkipNoTechId)]
        [InlineData("", false, true, false, FreeTechUnlockCapturePatch.SkipNoTechId)]
        public void DecideCapture_OnlyANewlyAvailableNodeOutsideReplay(
            string techId, bool wasAvailable, bool nowAvailable, bool replaying, string expected)
        {
            Assert.Equal(expected,
                FreeTechUnlockCapturePatch.DecideCapture(techId, wasAvailable, nowAvailable, replaying));
        }

        [Fact]
        public void Report_NoSubscriber_LogsAndDrops_WithSubscriber_Delivers()
        {
            FreeTechUnlockCapturePatch.Report(new FreeTechUnlock { TechId = GiftTech });
            Assert.Contains(logLines, l => l.Contains("[FreeTechUnlockCapture]")
                && l.Contains("no subscribed recorder") && l.Contains(GiftTech));

            FreeTechUnlock seen = default(FreeTechUnlock);
            FreeTechUnlockCapturePatch.FreeUnlockCaptured += u => seen = u;
            FreeTechUnlockCapturePatch.Report(new FreeTechUnlock { TechId = GiftTech, NodeCost = 45f });
            Assert.Equal(GiftTech, seen.TechId);
            Assert.Equal(45f, seen.NodeCost);
        }

        // ================================================================
        // Detail + converter + display
        // ================================================================

        // catches: a culture-dependent nodeCost (de-DE "45,5") breaking the ';'-separated detail.
        [Fact]
        public void Detail_IsInvariant_AndCarriesTheFreeFlag()
        {
            var saved = Thread.CurrentThread.CurrentCulture;
            try
            {
                Thread.CurrentThread.CurrentCulture = new CultureInfo("de-DE");
                string detail = GameStateRecorder.BuildFreeTechUnlockDetail(45.5f, new[] { "a", "b" });
                Assert.Equal("cost=0;free=1;nodeCost=45.5;parts=a,b", detail);
                Assert.Equal("cost=0;free=1;nodeCost=0;parts=", GameStateRecorder.BuildFreeTechUnlockDetail(0f, null));
            }
            finally
            {
                Thread.CurrentThread.CurrentCulture = saved;
            }
        }

        // catches: the converter reading nodeCost (the node's price) as the charged cost, which
        // would bill a gift.
        [Fact]
        public void Converter_FreeEvent_IsAZeroCostScienceSpendingRow()
        {
            var evt = new GameStateEvent
            {
                ut = 5000.0,
                eventType = GameStateEventType.TechResearched,
                key = GiftTech,
                detail = GameStateRecorder.BuildFreeTechUnlockDetail(45f, new[] { "liquidEngine2" }),
            };
            var row = GameStateEventConverter.ConvertEvent(evt, "recA");
            Assert.NotNull(row);
            Assert.Equal(GameActionType.ScienceSpending, row.Type);
            Assert.Equal(GiftTech, row.NodeId);
            Assert.Equal(0f, row.Cost);
            Assert.Equal(5000.0, row.UT);
            Assert.Equal("recA", row.RecordingId);
        }

        [Fact]
        public void Display_FreeEvent_ReadsFree()
        {
            var evt = new GameStateEvent
            {
                eventType = GameStateEventType.TechResearched,
                key = GiftTech,
                detail = GameStateRecorder.BuildFreeTechUnlockDetail(45f, null),
            };
            Assert.Equal("\"" + GiftTech + "\" (free)", GameStateEventDisplay.GetDisplayDescription(evt));
        }

        // ================================================================
        // Capture core
        // ================================================================

        // catches: the defect's capture half - a free unlock at KSC reaching no ledger row.
        [Fact]
        public void Capture_Untagged_FilesOneEventAndOneZeroCostRow()
        {
            new GameStateRecorder().CaptureFreeTechUnlock(GiftTech, 45f, new[] { "liquidEngine2" }, 5000.0, 12.0);

            var events = TechEvents();
            Assert.Single(events);
            Assert.Equal(GiftTech, events[0].key);
            Assert.Equal("1", GameStateEventDisplay.ExtractDetailField(events[0].detail, "free"));
            Assert.Equal(12.0, events[0].valueBefore);
            Assert.Equal(12.0, events[0].valueAfter);

            var rows = TechRows();
            Assert.Single(rows);
            Assert.Equal(GiftTech, rows[0].NodeId);
            Assert.Equal(0f, rows[0].Cost);
            Assert.True(string.IsNullOrEmpty(rows[0].RecordingId));
            Assert.Contains(logLines, l => l.Contains("[GameStateRecorder]")
                && l.Contains("TechResearched '" + GiftTech + "' free unlock")
                && l.Contains("nodeCost=45") && l.Contains("ut=5000"));
        }

        // catches: an in-flight gift being written to the ledger at once instead of riding the
        // live recording to its commit (a discarded flight must not keep its gift).
        [Fact]
        public void Capture_TaggedToLiveRecording_StaysOffTheLedger()
        {
            GameStateRecorder.TagResolverForTesting = () => "recA";
            GameStateRecorder.HasLiveRecorderProviderForTesting = () => true;

            new GameStateRecorder().CaptureFreeTechUnlock(GiftTech, 45f, null, 5000.0, 0.0);

            var events = TechEvents();
            Assert.Single(events);
            Assert.Equal("recA", events[0].recordingId);
            Assert.Empty(TechRows());
        }

        [Fact]
        public void Capture_DuringReplay_IsSuppressed()
        {
            GameStateRecorder.IsReplayingActions = true;
            new GameStateRecorder().CaptureFreeTechUnlock(GiftTech, 45f, null, 5000.0, 0.0);

            Assert.Empty(TechEvents());
            Assert.Empty(TechRows());
            Assert.Contains(logLines, l => l.Contains("Suppressed free TechResearched event during action replay"));
        }

        [Fact]
        public void Capture_NoTechId_IsRejected()
        {
            new GameStateRecorder().CaptureFreeTechUnlock(null, 45f, null, 5000.0, 0.0);
            Assert.Empty(TechEvents());
            Assert.Contains(logLines, l => l.Contains("free-unlock-tech-id-missing"));
        }

        // ================================================================
        // A mod's own RDTech.UnlockTech (todo MOD-FREE-TECH-UNLOCK-CHARGED)
        // ================================================================

        // catches: a node a mod opens without taking science being booked at its price, which
        // emptied the pool and left a debt.
        [Fact]
        public void Research_WithNoScienceCharge_IsFiledAsAFreeUnlock()
        {
            new GameStateRecorder().CaptureTechResearch(GiftTech, 90f, new[] { "liquidEngine2" }, 5000.0, 20.0);

            var row = Assert.Single(TechRows());
            Assert.Equal(GiftTech, row.NodeId);
            Assert.Equal(0f, row.Cost);
            Assert.Equal("cost=0;free=1;nodeCost=90;parts=liquidEngine2", Assert.Single(TechEvents()).detail);
            Assert.Contains(logLines, l => l.Contains("TechResearched '" + GiftTech + "' free unlock")
                && l.Contains("reason=UnlockTech with no science charge"));
        }

        // catches: an ordinary research read as free, also when a strategy paid the whole price
        // (value unchanged) or the charge is the first science change the recorder sees (NaN).
        [Theory]
        [InlineData(100.0)]
        [InlineData(10.0)]
        [InlineData(double.NaN)]
        public void Research_AfterStocksCharge_IsFiledAtItsPrice(double scienceBefore)
        {
            var recorder = new GameStateRecorder();
            recorder.NoteTechCharge("RnDTechResearch", scienceBefore, 10.0, 5000.0);
            recorder.CaptureTechResearch(GiftTech, 90f, new[] { "a", "b" }, 5000.0, 10.0);

            Assert.Equal(90f, Assert.Single(TechRows()).Cost);
            var evt = Assert.Single(TechEvents());
            Assert.Equal("cost=90;parts=a,b", evt.detail);
            Assert.Equal(100.0, evt.valueBefore);
            Assert.Equal(10.0, evt.valueAfter);
        }

        // catches: a charge that is not this research's (another reason, a refund, an earlier
        // moment, or one an earlier research already took) making a free unlock read as paid.
        [Theory]
        [InlineData("Progression", 100.0, 10.0, 5000.0)]
        [InlineData("RnDTechResearch", 10.0, 100.0, 5000.0)]
        [InlineData("RnDTechResearch", 100.0, 10.0, 4990.0)]
        public void Research_AfterAnUnrelatedChange_IsFree(string reason, double before, double after, double ut)
        {
            var recorder = new GameStateRecorder();
            recorder.NoteTechCharge(reason, before, after, ut);
            recorder.CaptureTechResearch(GiftTech, 90f, null, 5000.0, 10.0);
            Assert.Equal(0f, Assert.Single(TechRows()).Cost);
        }

        // catches: the science handler no longer noting the charge, which would file every
        // ordinary research as free (the cells here call NoteTechCharge themselves).
        [Fact]
        public void ScienceHandler_NotesTheCharge_BeforeAnyReturn()
        {
            string source = SourceScanText.StripCSharpComments(
                TooltipEchoBudgetTests.ReadParsekSource("GameActions/GameStateRecorder.cs"));
            int start = source.IndexOf("private void OnScienceChanged(", StringComparison.Ordinal);
            Assert.True(start >= 0);
            int note = source.IndexOf("NoteTechCharge(reason.ToString(), oldScience, newScience", start, StringComparison.Ordinal);
            int firstReturn = source.IndexOf("return;", start, StringComparison.Ordinal);
            Assert.True(note > start && note < firstReturn);
        }

        [Fact]
        public void Research_OneChargePaysForOneNode_TwoChargesAtOneMomentPayForTwo()
        {
            var recorder = new GameStateRecorder();
            recorder.NoteTechCharge("RnDTechResearch", 100.0, 55.0, 5000.0);
            recorder.CaptureTechResearch("paidA", 45f, null, 5000.0, 55.0);
            recorder.NoteTechCharge("RnDTechResearch", 55.0, 10.0, 5000.0);
            recorder.CaptureTechResearch("paidB", 45f, null, 5000.0, 10.0);
            recorder.CaptureTechResearch("free", 90f, null, 5000.0, 10.0);

            Assert.Equal(new[] { "paidA:45", "paidB:45", "free:0" },
                TechRows().Select(r => r.NodeId + ":" + r.Cost.ToString("R", CultureInfo.InvariantCulture)));
        }

        // ================================================================
        // The walk
        // ================================================================

        private ScienceModule RegisterScience()
        {
            var science = new ScienceModule();
            modules.Register(science, RecalculationModuleSet.ModuleTier.SecondTier);
            return science;
        }

        private static GameAction TechRow(string actionId, double ut, long cseq, string nodeId, float cost)
        {
            return new GameAction
            {
                ActionId = actionId, UT = ut, CaptureSequence = cseq,
                Type = GameActionType.ScienceSpending, NodeId = nodeId, Cost = cost
            };
        }

        // catches: a free row being refused or charged, which would leave it out of the patch
        // target (Affordable is the "researched by the walk" contract) or bill a gift.
        [Fact]
        public void Walk_FreeRow_IsResearchedAndChargesNothing()
        {
            var science = RegisterScience();
            var actions = new List<GameAction>
            {
                new GameAction { UT = 0, Type = GameActionType.ScienceInitial, InitialScience = 10f },
                TechRow("free", 5000.0, 10, GiftTech, 0f),
            };

            RecalculationEngine.Recalculate(modules, actions);

            Assert.True(actions[1].Affordable);
            Assert.True(actions[1].Effective);
            Assert.Equal(10.0, science.GetRunningScience(), 3);
        }

        // catches: a paid research of the same node earlier on the new timeline (captured
        // after the gift) being refunded or double-charged by the later free row.
        [Fact]
        public void Walk_PaidEarlierThenFreeRepeat_FreeRowIsANoOp()
        {
            var science = RegisterScience();
            var actions = new List<GameAction>
            {
                new GameAction { UT = 0, Type = GameActionType.ScienceInitial, InitialScience = 100f },
                TechRow("free", 5000.0, 10, GiftTech, 0f),
                TechRow("paid", 3000.0, 20, GiftTech, 45f),
            };

            RecalculationEngine.Recalculate(modules, actions);

            Assert.Equal(55.0, science.GetRunningScience(), 3);
            var free = actions.Single(a => a.ActionId == "free");
            Assert.False(free.Effective);
            Assert.Equal(GameActionNotCountedReason.PurchaseAlreadyOwned, free.NotCountedReason);
            Assert.True(actions.Single(a => a.ActionId == "paid").Affordable);
        }

        // ================================================================
        // Non-rewind discard: KSP keeps the node, so the ledger must too
        // ================================================================

        private static void AddTaggedTech(string recordingId, double ut, string detail)
        {
            var e = new GameStateEvent
            {
                ut = ut,
                eventType = GameStateEventType.TechResearched,
                key = GiftTech,
                detail = detail,
                recordingId = recordingId,
            };
            GameStateStore.AddEvent(ref e);
        }

        // catches: a discarded flight's gift being dropped with its tagged event while KSP
        // keeps the node, so the next tech patch re-locks it.
        [Fact]
        public void Discard_FreeUnlock_IsReHomedAsAnUntaggedZeroCostRow()
        {
            GameStateRecorder.TagResolverForTesting = () => "rec-A";
            GameStateRecorder.HasLiveRecorderProviderForTesting = () => true;
            new GameStateRecorder().CaptureFreeTechUnlock(GiftTech, 45f, null, 5000.0, 0.0);
            Assert.Empty(TechRows());

            LedgerOrchestrator.PreserveIrreversibleLiveGameplayOnDiscard(new HashSet<string> { "rec-A" }, "test");

            var rows = TechRows();
            Assert.Single(rows);
            Assert.Equal(GiftTech, rows[0].NodeId);
            Assert.Equal(0f, rows[0].Cost);
            Assert.Equal(5000.0, rows[0].UT);
            Assert.True(string.IsNullOrEmpty(rows[0].RecordingId));
            Assert.Contains(logLines, l => l.Contains("PreserveIrreversibleLiveGameplayOnDiscard (test): re-homed 1")
                && l.Contains("freeTech=1"));
        }

        // catches: a paid research tagged to a flight (research is a Space Center act, filed
        // untagged at once) being re-homed as a second, charged row.
        [Fact]
        public void Discard_PaidResearch_IsNotReHomed()
        {
            AddTaggedTech("rec-A", 5000.0, "cost=45;parts=");
            Assert.False(LedgerOrchestrator.IsIrreversibleLiveGameplayEvent(GameStateStore.Events[0]));

            LedgerOrchestrator.PreserveIrreversibleLiveGameplayOnDiscard(new HashSet<string> { "rec-A" }, "test");

            Assert.Empty(TechRows());
        }

        // catches: a substring match on "free=1" reading the marker out of another field's value.
        [Theory]
        [InlineData("cost=45;parts=free=1")]
        [InlineData("cost=45;nonfree=1;parts=")]
        [InlineData("cost=45;free=10;parts=")]
        public void Discard_FreeMarkerOnlyInsideAnotherValue_IsNotMatched(string detail)
        {
            AddTaggedTech("rec-A", 5000.0, detail);
            Assert.False(LedgerOrchestrator.IsFreeTechUnlockEvent(GameStateStore.Events[0]));

            LedgerOrchestrator.PreserveIrreversibleLiveGameplayOnDiscard(new HashSet<string> { "rec-A" }, "test");

            Assert.Empty(TechRows());
        }

        // catches: the committed-tree restore attempt's discard tail dropping a gift the clone
        // earned after its cutoff.
        [Fact]
        public void RestoreAttemptTailDiscard_FreeUnlockAfterCutoff_IsReHomed()
        {
            AddTaggedTech("rec-A", 5000.0, GameStateRecorder.BuildFreeTechUnlockDetail(45f, null));

            LedgerOrchestrator.PreserveIrreversibleRestoreAttemptTailsOnDiscard(
                new Dictionary<string, double> { { "rec-A", 4000.0 } }, "test");

            var rows = TechRows();
            Assert.Single(rows);
            Assert.Equal(0f, rows[0].Cost);
            Assert.True(string.IsNullOrEmpty(rows[0].RecordingId));
        }

        // ================================================================
        // Headline regression
        // ================================================================

        // catches: the defect end to end. Flight A launches at UT 100 (baseline B0, no gift), its
        // probe is gifted GiftTech at UT 5000, the commit at 6000 captures B1 holding it. A
        // Rewind-to-Launch prunes B1. Without a ledger row for the gift, every later tech patch
        // target (B0 + rows) lacks it, so PatchTechTree re-locks it for good.
        [Fact]
        public void RewindPrunesTheCommitBaseline_FreeRowKeepsTheGiftInThePatchTarget()
        {
            Ledger.AddAction(new GameAction { UT = 0, Type = GameActionType.ScienceInitial, InitialScience = 20f });

            var b0 = new GameStateBaseline { ut = 100.0 };
            b0.researchedTechIds.Add(StartTech);
            GameStateStore.AddBaseline(b0);

            // The real capture door (KSC-untagged here, so the row lands directly).
            new GameStateRecorder().CaptureFreeTechUnlock(GiftTech, 45f, null, 5000.0, 20.0);

            var b1 = new GameStateBaseline { ut = 6000.0 };
            b1.researchedTechIds.Add(StartTech);
            b1.researchedTechIds.Add(GiftTech);
            GameStateStore.AddBaseline(b1);

            GameStateStore.PruneBaselinesAfterUT(100.0, preserveEarliest: true, deleteFiles: false);
            Assert.Single(GameStateStore.Baselines);

            LedgerOrchestrator.RecalculateAndPatch(7000.0);

            var target = KspStatePatcher.BuildTargetTechIdsForPatch(GameStateStore.Baselines, Ledger.Actions, 7000.0);
            Assert.NotNull(target);
            Assert.Contains(StartTech, target);
            Assert.Contains(GiftTech, target);

            var before = KspStatePatcher.BuildTargetTechIdsForPatch(GameStateStore.Baselines, Ledger.Actions, 4000.0);
            Assert.NotNull(before);
            Assert.Contains(StartTech, before);
            Assert.DoesNotContain(GiftTech, before);

            // The committed-unlock pass (cutoff-less walk at the live clock) reaches it too.
            Assert.Contains(GiftTech, KspStatePatcher.BuildCommittedTechUnlockIdsForPatch(Ledger.Actions, 7000.0));
            Assert.DoesNotContain(GiftTech, KspStatePatcher.BuildCommittedTechUnlockIdsForPatch(Ledger.Actions, 4000.0));
        }

        // ================================================================
        // CHEAT-MAX-TECH-PRELEDGER-PARTS: Max tech over an already researched node
        // ================================================================

        private const string PreLedgerTech = "basicRocketry";

        private static AvailablePart Part(string name, string tech) =>
            new AvailablePart { name = name, TechRequired = tech };

        /// <summary>What stock's UnlockProtoTechNode writes with entry purchase required
        /// (decompiled 1.12.5): a NEW Available node with no parts bought.</summary>
        private static ProtoTechNode StockReplacementNode(string techId) =>
            new ProtoTechNode
            {
                techID = techId,
                state = RDTech.State.Available,
                scienceCost = 5,
                partsPurchased = new List<AvailablePart>()
            };

        // catches: the prefix keeping a reference to the list stock is about to orphan instead
        // of a copy, and a locked or empty node arming a restore.
        [Fact]
        public void BuildPrefixState_CopiesOnlyAnAvailableNodesPurchasedParts()
        {
            var booster = Part("solidBooster.sm", PreLedgerTech);
            var live = new ProtoTechNode
            {
                techID = PreLedgerTech, state = RDTech.State.Available,
                partsPurchased = new List<AvailablePart> { booster }
            };

            var state = FreeTechUnlockCapturePatch.BuildPrefixState(PreLedgerTech, live);
            live.partsPurchased.Clear();

            Assert.True(state.Armed);
            Assert.True(state.WasAvailable);
            Assert.Same(booster, Assert.Single(state.PurchasedBefore));

            Assert.Null(FreeTechUnlockCapturePatch.BuildPrefixState(GiftTech, null).PurchasedBefore);
            Assert.False(FreeTechUnlockCapturePatch.BuildPrefixState(GiftTech, null).WasAvailable);
            var unavailable = new ProtoTechNode
            {
                techID = GiftTech, state = RDTech.State.Unavailable,
                partsPurchased = new List<AvailablePart> { Part("x", GiftTech) }
            };
            Assert.Null(FreeTechUnlockCapturePatch.BuildPrefixState(GiftTech, unavailable).PurchasedBefore);
            var noParts = new ProtoTechNode { techID = GiftTech, state = RDTech.State.Available };
            Assert.Null(FreeTechUnlockCapturePatch.BuildPrefixState(GiftTech, noParts).PurchasedBefore);
        }

        // catches: a restore that duplicates a part stock (or bypass-entry-purchase) already
        // listed, that writes into a node the call did not leave Available, or that runs
        // without a prefix.
        [Fact]
        public void RestorePurchasedParts_PutsBackOnlyWhatTheNewNodeLacks()
        {
            var booster = Part("solidBooster.sm", PreLedgerTech);
            var engine = Part("liquidEngine.v2", PreLedgerTech);
            var state = FreeTechUnlockCapturePatch.BuildPrefixState(PreLedgerTech, new ProtoTechNode
            {
                techID = PreLedgerTech, state = RDTech.State.Available,
                partsPurchased = new List<AvailablePart> { booster, engine }
            });

            // Bypass on: stock already listed every part (a same-name copy counts as listed).
            var bypass = StockReplacementNode(PreLedgerTech);
            bypass.partsPurchased.Add(Part("solidBooster.sm", PreLedgerTech));
            bypass.partsPurchased.Add(engine);
            Assert.Empty(FreeTechUnlockCapturePatch.RestorePurchasedParts(state, bypass));
            Assert.Equal(2, bypass.partsPurchased.Count);

            var replaced = StockReplacementNode(PreLedgerTech);
            replaced.partsPurchased = null;
            Assert.Equal(new[] { "solidBooster.sm", "liquidEngine.v2" },
                FreeTechUnlockCapturePatch.RestorePurchasedParts(state, replaced).ToArray());
            Assert.Equal(new[] { booster, engine }, replaced.partsPurchased.ToArray());

            var relocked = StockReplacementNode(PreLedgerTech);
            relocked.state = RDTech.State.Unavailable;
            Assert.Empty(FreeTechUnlockCapturePatch.RestorePurchasedParts(state, relocked));
            Assert.Empty(relocked.partsPurchased);
            Assert.Empty(FreeTechUnlockCapturePatch.RestorePurchasedParts(state, null));
            Assert.Empty(FreeTechUnlockCapturePatch.RestorePurchasedParts(
                default(FreeTechUnlockCapturePatch.PrefixState), StockReplacementNode(PreLedgerTech)));
        }

        // catches: the defect end to end. A career researched basicRocketry and bought the
        // booster before Parsek's ledger began (baseline B0 holds the node, no purchase row);
        // the liquid engine was bought on the ledger. Max tech then runs UnlockProtoTechNode on
        // every node: basicRocketry gets a new node with no parts bought, the locked GiftTech is
        // captured as a free row. The recalculation (tech patch and part patch both add-only)
        // re-adds only the engine, which has a row; without the patch's restore the booster
        // stays unbought for good, also across a rewind to before the cheat.
        [Fact]
        public void MaxTech_PreLedgerPurchasedPart_SurvivesTheUnlockAndTheRecalculation()
        {
            Ledger.AddAction(new GameAction { UT = 0, Type = GameActionType.ScienceInitial, InitialScience = 20f });
            Ledger.AddAction(new GameAction { UT = 0, Type = GameActionType.FundsInitial, InitialFunds = 50000f });
            Ledger.AddAction(new GameAction
            {
                UT = 3000, Type = GameActionType.FundsSpending, FundsSpendingSource = FundsSpendingSource.Other,
                FundsSpent = 1000f, DedupKey = "liquidEngine.v2"
            });
            var b0 = new GameStateBaseline { ut = 100.0 };
            b0.researchedTechIds.Add(StartTech);
            b0.researchedTechIds.Add(PreLedgerTech);
            GameStateStore.AddBaseline(b0);

            var booster = Part("solidBooster.sm", PreLedgerTech);
            var engine = Part("liquidEngine.v2", PreLedgerTech);
            var parts = new Dictionary<string, AvailablePart> { { booster.name, booster }, { engine.name, engine } };
            var live = new Dictionary<string, ProtoTechNode>
            {
                {
                    PreLedgerTech, new ProtoTechNode
                    {
                        techID = PreLedgerTech, state = RDTech.State.Available,
                        partsPurchased = new List<AvailablePart> { booster, engine }
                    }
                }
            };

            // Max tech at UT 5000: the researched node is replaced, the locked one captured.
            var researchedState = FreeTechUnlockCapturePatch.BuildPrefixState(PreLedgerTech, live[PreLedgerTech]);
            live[PreLedgerTech] = StockReplacementNode(PreLedgerTech);
            Assert.Equal(FreeTechUnlockCapturePatch.SkipAlreadyAvailable,
                FreeTechUnlockCapturePatch.DecideCapture(PreLedgerTech, researchedState.WasAvailable, true, false));
            var lockedState = FreeTechUnlockCapturePatch.BuildPrefixState(GiftTech, null);
            live[GiftTech] = StockReplacementNode(GiftTech);
            Assert.Null(FreeTechUnlockCapturePatch.DecideCapture(GiftTech, lockedState.WasAvailable, true, false));
            new GameStateRecorder().CaptureFreeTechUnlock(GiftTech, 45f, null, 5000.0, 20.0);
            Assert.Empty(FreeTechUnlockCapturePatch.RestorePurchasedParts(lockedState, live[GiftTech]));

            // Without the restore: the ledger-driven part patch brings back the engine only.
            var unpatched = new Dictionary<string, ProtoTechNode>
            {
                { PreLedgerTech, StockReplacementNode(PreLedgerTech) }
            };
            ApplyLedgerPartPatch(unpatched, parts, 7000.0);
            Assert.Equal(new[] { engine }, unpatched[PreLedgerTech].partsPurchased.ToArray());

            // With it: the postfix puts both back before anything else runs.
            Assert.Equal(new[] { "solidBooster.sm", "liquidEngine.v2" },
                FreeTechUnlockCapturePatch.RestorePurchasedParts(researchedState, live[PreLedgerTech]).ToArray());

            LedgerOrchestrator.RecalculateAndPatch(7000.0);

            var target = KspStatePatcher.BuildTargetTechIdsForPatch(GameStateStore.Baselines, Ledger.Actions, 7000.0);
            Assert.Contains(PreLedgerTech, target); // kept: PatchTechTree reuses the live node and its parts
            Assert.Contains(GiftTech, target);
            var result = ApplyLedgerPartPatch(live, parts, 7000.0);
            Assert.Equal(0, result.Added);
            Assert.Equal(1, result.AlreadyPurchased);
            Assert.Equal(new[] { booster, engine }, live[PreLedgerTech].partsPurchased.ToArray());

            // A rewind to before the cheat re-locks only the cheat's node.
            var rewound = KspStatePatcher.BuildTargetTechIdsForPatch(GameStateStore.Baselines, Ledger.Actions, 4000.0);
            Assert.Contains(PreLedgerTech, rewound);
            Assert.DoesNotContain(GiftTech, rewound);
            ApplyLedgerPartPatch(live, parts, 4000.0);
            Assert.Equal(new[] { booster, engine }, live[PreLedgerTech].partsPurchased.ToArray());
        }

        /// <summary>The add-only part patch over a fake R&amp;D: the names the ledger plan
        /// marks purchased at <paramref name="ut"/>, applied as PatchPurchasedParts does.</summary>
        private static KspStatePatcher.PartPurchasePatchResult ApplyLedgerPartPatch(
            Dictionary<string, ProtoTechNode> nodes, Dictionary<string, AvailablePart> parts, double ut)
        {
            double? cutoff;
            var names = KspStatePatcher.PlanPurchasedPartNamesForPatch(Ledger.Actions, ut, ut, ut, out cutoff);
            Assert.NotNull(names);
            Assert.DoesNotContain("solidBooster.sm", names); // no row: nothing on the ledger brings it back
            return KspStatePatcher.ApplyPartPurchasePatch(
                names,
                n => parts.TryGetValue(n, out var ap) ? ap.TechRequired : null,
                t => nodes.TryGetValue(t, out var node) && node.state == RDTech.State.Available,
                n => nodes.TryGetValue(parts[n].TechRequired, out var node)
                    && KspStatePatcher.ContainsPurchasedPart(node.partsPurchased, parts[n]),
                n => nodes[parts[n].TechRequired].partsPurchased.Add(parts[n]));
        }
    }
}
