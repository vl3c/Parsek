using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Pure cells for <see cref="LoadReconcilePolicy"/> (the load-kind x state-category table,
    /// its two classifiers and the known-gap ids) and for <see cref="DiscardReFlyLoadIntent"/>.
    /// The wiring into OnLoad and RevertInterceptor is pinned by
    /// <see cref="LoadReconcileWiringGateTests"/>.
    /// </summary>
    [Collection("Sequential")]
    public class LoadReconcilePolicyTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();
        private readonly bool priorParsekLogSuppress;

        public LoadReconcilePolicyTests()
        {
            priorParsekLogSuppress = ParsekLog.SuppressLogging;
            ParsekLog.ResetTestOverrides();
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            DiscardReFlyLoadIntent.ResetForTesting();
        }

        public void Dispose()
        {
            DiscardReFlyLoadIntent.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = priorParsekLogSuppress;
        }

        private static IEnumerable<LoadKind> AllKinds()
            => Enum.GetValues(typeof(LoadKind)).Cast<LoadKind>();

        private static IEnumerable<LoadStateCategory> AllCategories()
            => Enum.GetValues(typeof(LoadStateCategory)).Cast<LoadStateCategory>();

        private static readonly LoadKind[] RefinedInSessionKinds =
        {
            LoadKind.StockRevert, LoadKind.QuickloadFlight, LoadKind.InSessionOther,
        };

        // ---- classifiers ----

        [Theory]
        // initialLoadDone false: always Cold, whatever else is set.
        [InlineData(false, false, false, false, (int)EarlyLoadKind.Cold)]
        [InlineData(false, false, false, true, (int)EarlyLoadKind.Cold)]
        [InlineData(false, false, true, false, (int)EarlyLoadKind.Cold)]
        [InlineData(false, false, true, true, (int)EarlyLoadKind.Cold)]
        [InlineData(false, true, false, false, (int)EarlyLoadKind.Cold)]
        [InlineData(false, true, false, true, (int)EarlyLoadKind.Cold)]
        [InlineData(false, true, true, false, (int)EarlyLoadKind.Cold)]
        [InlineData(false, true, true, true, (int)EarlyLoadKind.Cold)]
        // rewinding wins over a pending Re-Fly invoke and a discard intent.
        [InlineData(true, true, false, false, (int)EarlyLoadKind.PlainRewind)]
        [InlineData(true, true, false, true, (int)EarlyLoadKind.PlainRewind)]
        [InlineData(true, true, true, false, (int)EarlyLoadKind.PlainRewind)]
        [InlineData(true, true, true, true, (int)EarlyLoadKind.PlainRewind)]
        // a pending Re-Fly invoke wins over a discard intent.
        [InlineData(true, false, true, false, (int)EarlyLoadKind.ReFlyStart)]
        [InlineData(true, false, true, true, (int)EarlyLoadKind.ReFlyStart)]
        [InlineData(true, false, false, true, (int)EarlyLoadKind.DiscardReFly)]
        [InlineData(true, false, false, false, (int)EarlyLoadKind.InSession)]
        public void ClassifyEarly_TruthTable(
            bool initialLoadDone, bool rewinding, bool reFlyInvoke, bool discard, int expected)
        {
            // No save-file load announced: today's precedence, whatever the revert detector holds.
            foreach (bool revertPending in new[] { false, true })
            {
                Assert.Equal((EarlyLoadKind)expected,
                    LoadReconcilePolicy.ClassifyEarly(initialLoadDone, rewinding, reFlyInvoke, discard,
                        saveFileLoadPending: false, revertPending: revertPending));
            }
        }

        [Theory]
        // A save-file load with no revert pending is Cold once the rewind / Re-Fly start /
        // Discard Re-fly checks pass (design-load-restores-the-save.md 4.1).
        [InlineData(true, false, false, false, false, (int)EarlyLoadKind.Cold)]
        // A revert wins: stock fires the save-file event inside RevertToLaunch / RevertToPrelaunch.
        [InlineData(true, false, false, false, true, (int)EarlyLoadKind.InSession)]
        // The earlier rules keep their precedence over a save-file load.
        [InlineData(true, true, false, false, false, (int)EarlyLoadKind.PlainRewind)]
        [InlineData(true, false, true, false, false, (int)EarlyLoadKind.ReFlyStart)]
        [InlineData(true, false, false, true, false, (int)EarlyLoadKind.DiscardReFly)]
        [InlineData(true, true, false, false, true, (int)EarlyLoadKind.PlainRewind)]
        [InlineData(true, false, true, false, true, (int)EarlyLoadKind.ReFlyStart)]
        [InlineData(true, false, false, true, true, (int)EarlyLoadKind.DiscardReFly)]
        // initialLoadDone false is Cold already (reason boot / main-menu / folder-change / batch).
        [InlineData(false, false, false, false, false, (int)EarlyLoadKind.Cold)]
        [InlineData(false, false, false, false, true, (int)EarlyLoadKind.Cold)]
        public void ClassifyEarly_SaveFileLoad_TruthTable(
            bool initialLoadDone, bool rewinding, bool reFlyInvoke, bool discard, bool revertPending, int expected)
        {
            Assert.Equal((EarlyLoadKind)expected,
                LoadReconcilePolicy.ClassifyEarly(initialLoadDone, rewinding, reFlyInvoke, discard,
                    saveFileLoadPending: true, revertPending: revertPending));
        }

        [Theory]
        [InlineData((int)EarlyLoadKind.Cold, true, 3, "s1", "s1", "save-file")]
        [InlineData((int)EarlyLoadKind.Cold, true, 0, null, "s1", "save-file")]
        [InlineData((int)EarlyLoadKind.Cold, false, 0, null, "s1", "boot")]
        [InlineData((int)EarlyLoadKind.Cold, false, 0, "s1", "s1", "boot")]
        [InlineData((int)EarlyLoadKind.Cold, false, 1, null, "s1", "main-menu")]
        [InlineData((int)EarlyLoadKind.Cold, false, 3, "s0", "s1", "folder-change")]
        [InlineData((int)EarlyLoadKind.Cold, false, 2, "s1", "s1", "batch")]
        [InlineData((int)EarlyLoadKind.InSession, true, 2, "s1", "s1", null)]
        [InlineData((int)EarlyLoadKind.PlainRewind, true, 2, "s1", "s1", null)]
        [InlineData((int)EarlyLoadKind.ReFlyStart, true, 2, "s1", "s1", null)]
        [InlineData((int)EarlyLoadKind.DiscardReFly, true, 2, "s1", "s1", null)]
        public void ResolveColdReason_NamesTheCause(
            int early, bool initialLoadDone, int coldLoadsBefore, string before, string current, string expected)
        {
            string reason = LoadReconcilePolicy.ResolveColdReason(
                (EarlyLoadKind)early, initialLoadDone, coldLoadsBefore, before, current);
            Assert.Equal(expected, reason);
            if (reason != null)
                Assert.Contains(reason, LoadReconcilePolicy.ColdReasons);
        }

        [Fact]
        public void ColdReason_SaveFileIsTheOnlyColdLoadWithInitialLoadDone()
        {
            // Pins the link OnLoad relies on: ClassifyEarly says Cold with initialLoadDone true
            // only for an announced save-file load with no revert, and that is the one load
            // ResolveColdReason names save-file.
            foreach (bool rewinding in new[] { false, true })
            foreach (bool reFly in new[] { false, true })
            foreach (bool discard in new[] { false, true })
            foreach (bool saveFile in new[] { false, true })
            foreach (bool revert in new[] { false, true })
            {
                EarlyLoadKind early = LoadReconcilePolicy.ClassifyEarly(true, rewinding, reFly, discard, saveFile, revert);
                bool saveFileCold = saveFile && !revert && !rewinding && !reFly && !discard;
                Assert.Equal(saveFileCold, early == EarlyLoadKind.Cold);
                Assert.Equal(saveFileCold ? LoadReconcilePolicy.ColdReasonSaveFile : null,
                    LoadReconcilePolicy.ResolveColdReason(early, true, 5, "f", "f"));
            }
        }

        [Theory]
        [InlineData(false, false, false, (int)LoadKind.InSessionOther)]
        [InlineData(false, false, true, (int)LoadKind.InSessionOther)]
        [InlineData(false, true, false, (int)LoadKind.InSessionOther)]
        [InlineData(false, true, true, (int)LoadKind.QuickloadFlight)]
        [InlineData(true, false, false, (int)LoadKind.StockRevert)]
        [InlineData(true, false, true, (int)LoadKind.StockRevert)]
        [InlineData(true, true, false, (int)LoadKind.StockRevert)]
        [InlineData(true, true, true, (int)LoadKind.StockRevert)]
        public void ClassifyRefined_InSession_TruthTable(
            bool isRevert, bool isFlightToFlight, bool utWentBackwards, int expected)
        {
            Assert.Equal((LoadKind)expected, LoadReconcilePolicy.ClassifyRefined(
                EarlyLoadKind.InSession, isRevert, isFlightToFlight, utWentBackwards));
        }

        [Theory]
        [InlineData((int)EarlyLoadKind.Cold, (int)LoadKind.Cold)]
        [InlineData((int)EarlyLoadKind.PlainRewind, (int)LoadKind.PlainRewind)]
        [InlineData((int)EarlyLoadKind.ReFlyStart, (int)LoadKind.ReFlyStart)]
        [InlineData((int)EarlyLoadKind.DiscardReFly, (int)LoadKind.DiscardReFly)]
        public void ClassifyRefined_NonInSessionKind_IsFinalWhateverTheRevertSignals(
            int earlyValue, int expectedValue)
        {
            var early = (EarlyLoadKind)earlyValue;
            var expected = (LoadKind)expectedValue;
            foreach (bool isRevert in new[] { false, true })
                foreach (bool f2f in new[] { false, true })
                    foreach (bool backwards in new[] { false, true })
                        Assert.Equal(expected,
                            LoadReconcilePolicy.ClassifyRefined(early, isRevert, f2f, backwards));
            Assert.Equal(expected, LoadReconcilePolicy.ToLoadKind(early));
        }

        [Fact]
        public void ToLoadKind_InSessionNeedsTheRefinedClassifier()
        {
            Assert.Throws<ArgumentException>(() => LoadReconcilePolicy.ToLoadKind(EarlyLoadKind.InSession));
        }

        [Fact]
        public void FormatClassificationLine_CarriesEveryInput()
        {
            Assert.Equal(
                "Load classified: early=InSession refined=QuickloadFlight scene=FLIGHT initialLoadDone=true "
                + "rewinding=false reFlyInvoke=false discardReFly=none handoff=present reason=OnDestroy "
                + "coldReason=none saveFileLoad=false revertPending=false intentAgeFrames=-1 nodeUT=NaN",
                LoadReconcilePolicy.FormatClassificationLine(
                    EarlyLoadKind.InSession, LoadKind.QuickloadFlight, "FLIGHT", true, false, false, null,
                    "present reason=OnDestroy", null, false, false, -1, double.NaN));
            Assert.Equal(
                "Load classified: early=DiscardReFly refined=DiscardReFly scene=EDITOR initialLoadDone=true "
                + "rewinding=false reFlyInvoke=false discardReFly=Prelaunch handoff=absent "
                + "coldReason=none saveFileLoad=false revertPending=false intentAgeFrames=-1 nodeUT=NaN",
                LoadReconcilePolicy.FormatClassificationLine(
                    EarlyLoadKind.DiscardReFly, LoadKind.DiscardReFly, "EDITOR", true, false, false, "Prelaunch", null,
                    null, false, false, -1, double.NaN));
            // The save-file load: Cold with initialLoadDone true at classification, the intent's
            // frame age and the loaded game's UT (design section 11).
            Assert.Equal(
                "Load classified: early=Cold refined=Cold scene=SPACECENTER initialLoadDone=true "
                + "rewinding=false reFlyInvoke=false discardReFly=none handoff=present reason=OnDestroy "
                + "coldReason=save-file saveFileLoad=true revertPending=false intentAgeFrames=12 nodeUT=409.90",
                LoadReconcilePolicy.FormatClassificationLine(
                    EarlyLoadKind.Cold, LoadKind.Cold, "SPACECENTER", true, false, false, null,
                    "present reason=OnDestroy", "save-file", true, false, 12, 409.9));
            // A revert consumed the intent and stayed in session.
            Assert.Equal(
                "Load classified: early=InSession refined=StockRevert scene=FLIGHT initialLoadDone=true "
                + "rewinding=false reFlyInvoke=false discardReFly=none handoff=absent "
                + "coldReason=none saveFileLoad=true revertPending=true intentAgeFrames=3 nodeUT=17.25",
                LoadReconcilePolicy.FormatClassificationLine(
                    EarlyLoadKind.InSession, LoadKind.StockRevert, "FLIGHT", true, false, false, null, null,
                    null, true, true, 3, 17.25));
        }

        [Fact]
        public void FormatClassificationLine_IsCultureInvariant()
        {
            var prior = System.Threading.Thread.CurrentThread.CurrentCulture;
            try
            {
                System.Threading.Thread.CurrentThread.CurrentCulture =
                    System.Globalization.CultureInfo.GetCultureInfo("de-DE");
                string line = LoadReconcilePolicy.FormatClassificationLine(
                    EarlyLoadKind.Cold, LoadKind.Cold, "FLIGHT", true, false, false, null, null,
                    "save-file", true, false, 1234, 1234.5);
                Assert.EndsWith("intentAgeFrames=1234 nodeUT=1234.50", line);
            }
            finally
            {
                System.Threading.Thread.CurrentThread.CurrentCulture = prior;
            }
        }

        // ---- the saveStamp canary ----

        [Fact]
        public void SaveStampCanary_ChecksOnlyTheInSessionReadsOfTheLastSave()
        {
            foreach (LoadKind kind in AllKinds())
            {
                Assert.Equal(kind == LoadKind.InSessionOther || kind == LoadKind.QuickloadFlight,
                    LoadReconcilePolicy.ShouldCheckSaveStamp(kind));
            }
        }

        [Theory]
        [InlineData("a", "a", false)]
        [InlineData("a", "b", true)]
        [InlineData(null, "b", false)]
        [InlineData("", "b", false)]
        [InlineData("a", null, false)]
        [InlineData(null, null, false)]
        public void SaveStampCanary_ForeignOnlyWhenBothStampsDiffer(string loaded, string last, bool expected)
        {
            Assert.Equal(expected, LoadReconcilePolicy.IsForeignSaveStamp(loaded, last));
        }

        // ---- the table ----

        [Fact]
        public void EveryKindHasADecisionForEveryCategory()
        {
            int cells = 0;
            foreach (LoadKind kind in AllKinds())
            {
                foreach (LoadStateCategory category in AllCategories())
                {
                    LoadReconcileDecision decision = LoadReconcilePolicy.Decide(kind, category);
                    Assert.True(Enum.IsDefined(typeof(LoadReconcileAction), decision.Action),
                        $"{kind} x {category}: undefined action {decision.Action}");
                    Assert.False(string.IsNullOrWhiteSpace(decision.Reason),
                        $"{kind} x {category}: every cell names the code that establishes it");
                    if (decision.KnownGapTodoId != null)
                        Assert.False(string.IsNullOrWhiteSpace(decision.KnownGapTodoId), $"{kind} x {category}");
                    cells++;
                }
            }
            Assert.Equal(
                Enum.GetValues(typeof(LoadKind)).Length * Enum.GetValues(typeof(LoadStateCategory)).Length,
                cells);
        }

        [Fact]
        public void EarlyDecisionsAreIdenticalAcrossRefinedInSessionKinds()
        {
            int early = 0;
            foreach (LoadStateCategory category in AllCategories())
            {
                if (!LoadReconcilePolicy.IsConsumedEarly(category))
                    continue;
                early++;
                LoadReconcileDecision first = LoadReconcilePolicy.Decide(RefinedInSessionKinds[0], category);
                foreach (LoadKind kind in RefinedInSessionKinds)
                {
                    Assert.True(first.Equals(LoadReconcilePolicy.Decide(kind, category)),
                        $"{category} is consumed in the OnLoad prologue, before the revert detector, so "
                        + $"{kind} must share {RefinedInSessionKinds[0]}'s decision");
                }
                Assert.Equal(first, LoadReconcilePolicy.DecideEarly(EarlyLoadKind.InSession, category));
            }
            Assert.True(early >= 12, "the nine staging nodes plus crew, kerbal slots and groups are early");
        }

        [Fact]
        public void DecideEarly_NonInSessionKind_IsDecideOfThatKind()
        {
            foreach (EarlyLoadKind early in new[]
                { EarlyLoadKind.Cold, EarlyLoadKind.PlainRewind, EarlyLoadKind.ReFlyStart, EarlyLoadKind.DiscardReFly })
            {
                foreach (LoadStateCategory category in AllCategories())
                {
                    Assert.Equal(
                        LoadReconcilePolicy.Decide(LoadReconcilePolicy.ToLoadKind(early), category),
                        LoadReconcilePolicy.DecideEarly(early, category));
                }
            }
        }

        [Fact]
        public void DecideEarly_ThrowsWhenTheRefinedKindsDisagree()
        {
            // The revert prune: only StockRevert prunes, so nothing before the revert detector
            // can decide it.
            var ex = Assert.Throws<InvalidOperationException>(() =>
                LoadReconcilePolicy.DecideEarly(EarlyLoadKind.InSession, LoadStateCategory.UntaggedLedgerRowsAfterCutoff));
            Assert.Contains("UntaggedLedgerRowsAfterCutoff", ex.Message);
        }

        [Fact]
        public void EveryStagingNodeCategoryIsConsumedEarly()
        {
            foreach (var kv in LoadReconcilePolicy.StagingNodeCategories)
                Assert.True(LoadReconcilePolicy.IsConsumedEarly(kv.Value), kv.Key + " -> " + kv.Value);
            Assert.Equal(9, LoadReconcilePolicy.StagingNodeCategories.Count);
            Assert.Equal(9, LoadReconcilePolicy.StagingNodeCategories.Values.Distinct().Count());
        }

        [Fact]
        public void DecideThrowsForUnknownMember()
        {
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                LoadReconcilePolicy.Decide((LoadKind)999, LoadStateCategory.SupersedeRows));
            foreach (LoadStateCategory category in AllCategories())
            {
                Assert.Throws<ArgumentOutOfRangeException>(() =>
                    LoadReconcilePolicy.Decide((LoadKind)999, category));
            }
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                LoadReconcilePolicy.Decide(LoadKind.Cold, (LoadStateCategory)999));
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                LoadReconcilePolicy.IsConsumedEarly((LoadStateCategory)999));
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                LoadReconcilePolicy.ToLoadKind((EarlyLoadKind)999));
        }

        [Fact]
        public void WiredCells_HoldTheDecisionsTheirConsumersRead()
        {
            // OnLoad passes Decide(refined, PendingScience) == Clear into DiscardStashedOnQuickload,
            // whose gate only passes on a QuickloadFlight load.
            Assert.Equal(LoadReconcileAction.Clear,
                LoadReconcilePolicy.Decide(LoadKind.QuickloadFlight, LoadStateCategory.PendingScience).Action);
            // Not wired (isRevert can be true on a ReFlyStart / DiscardReFly load), but the
            // revert prune is the only Prune in the column.
            // Phase 3 deleted the in-session retire of the untagged rows made after the save
            // (a player's load is a Cold save-file load whose ledger is the save's own), so no
            // load kind reconciles them at the cutoff any more.
            foreach (LoadKind kind in AllKinds())
            {
                var action = LoadReconcilePolicy.Decide(kind, LoadStateCategory.UntaggedLedgerRowsAfterCutoff).Action;
                Assert.Equal(kind == LoadKind.StockRevert, action == LoadReconcileAction.Prune);
                Assert.NotEqual(LoadReconcileAction.ReconcileAtCutoff, action);
            }
        }

        // catches: owner ruling 2026-12-11 (todo CHEAT-REAPPLY-ON-TIMELINE-TRAVEL) drifting from
        // the table: Parsek's own time travel keeps every live-only row (cheats, and mission and
        // mod income counted once), a stock revert or quickload drops the ones the loaded state
        // did not hold, a cold load reads the save's ledger.
        [Fact]
        public void LiveOnlyLedgerRowsCells_MatchTheLiveOnlyIncomeRule()
        {
            foreach (LoadKind kind in AllKinds())
            {
                var d = LoadReconcilePolicy.Decide(kind, LoadStateCategory.LiveOnlyLedgerRows);
                Assert.Null(d.KnownGapTodoId);
                Assert.Equal(StockShadowTakeBack.IsTimeTravelLoad(kind) && !LiveOnlyIncome.IsTimelineTravelLoad(kind)
                        ? LoadReconcileAction.Prune
                        : (kind == LoadKind.Cold ? LoadReconcileAction.Save : LoadReconcileAction.Keep),
                    d.Action);
                Assert.Equal(LiveOnlyIncome.IsTimelineTravelLoad(kind), d.Reason.Contains("keeps every cheat row"));
                Assert.Equal(LiveOnlyIncome.IsTimelineTravelLoad(kind), d.Reason.Contains("keeps mission and mod income")
                    && d.Reason.Contains("LiveOnlyIncome.DecideAbsorb"));
                Assert.Equal(kind == LoadKind.StockRevert || kind == LoadKind.QuickloadFlight,
                    d.Reason.Contains("ResolveRowsHeldByLoadedState"));
            }
            Assert.False(LoadReconcilePolicy.IsConsumedEarly(LoadStateCategory.LiveOnlyLedgerRows));
            Assert.Contains("LiveOnlyLedgerRows",
                LoadReconcilePolicy.Decide(LoadKind.Cold, LoadStateCategory.UntaggedLedgerRowsAfterCutoff).Reason
                + LoadReconcilePolicy.Decide(LoadKind.QuickloadFlight, LoadStateCategory.UntaggedLedgerRowsAfterCutoff).Reason);
        }

        // catches: a load kind added to or dropped from ParsekScenario.ClearDockMarksUndoneByLoad,
        // which reads this cell (todo DOCK-MARK-SURVIVES-UNDONE-DOCK).
        [Theory]
        [InlineData("Cold", "Save", "RecordingTreeRecordCodec")]
        [InlineData("PlainRewind", "ReconcileAtCutoff", "ClearDockMarksUndoneByRewind")]
        [InlineData("ReFlyStart", "MemoryUndoRevertedFlight", "ClearDockMarksUndoneByReFlyStart")]
        [InlineData("DiscardReFly", "MemoryUndoRevertedFlight", "ClearDockMarksUndoneByLoad")]
        [InlineData("StockRevert", "MemoryUndoRevertedFlight", "ClearDockMarksUndoneByLoad")]
        [InlineData("QuickloadFlight", "MemoryUndoRevertedFlight", "ClearDockMarksUndoneByLoad")]
        [InlineData("InSessionOther", "Memory", "scene change")]
        public void DockSupersedeMarksCells_NameTheirPass(string kind, string action, string pass)
        {
            var d = LoadReconcilePolicy.Decide(
                (LoadKind)Enum.Parse(typeof(LoadKind), kind), LoadStateCategory.DockSupersedeMarks);
            Assert.Equal(action, d.Action.ToString());
            Assert.Contains(pass, d.Reason);
            Assert.False(LoadReconcilePolicy.IsConsumedEarly(LoadStateCategory.DockSupersedeMarks));
        }

        [Fact]
        public void InSessionHandoffCells_HoldTheDecisionsStepAAndStepBRead()
        {
            // ParsekScenario.ApplyInSessionStagedStateHandoffStepA keys on these cells: the lists
            // decide Memory exactly on the in-session kinds (and the Discard Re-fly load), the
            // journal follows, the rewind points are partitioned by owner, and the marker comes
            // from memory only on the Discard Re-fly load.
            var handoffKinds = new[]
            {
                LoadKind.DiscardReFly, LoadKind.StockRevert, LoadKind.QuickloadFlight, LoadKind.InSessionOther,
            };
            foreach (LoadKind kind in AllKinds())
            {
                bool handoff = handoffKinds.Contains(kind);
                foreach (var category in new[]
                {
                    LoadStateCategory.SupersedeRows, LoadStateCategory.RewindRetirements,
                    LoadStateCategory.LedgerTombstones, LoadStateCategory.MergeJournal,
                })
                {
                    var d = LoadReconcilePolicy.Decide(kind, category);
                    Assert.Equal(handoff, d.Action == LoadReconcileAction.Memory);
                    Assert.False(d.IsKnownGap, kind + " x " + category);
                }
                var rps = LoadReconcilePolicy.Decide(kind, LoadStateCategory.RewindPoints);
                Assert.Equal(handoff, rps.Action == LoadReconcileAction.OwnerPartition);
                Assert.False(rps.IsKnownGap, kind + " x RewindPoints");
                var marker = LoadReconcilePolicy.Decide(kind, LoadStateCategory.ReFlyMarker);
                Assert.Equal(kind == LoadKind.DiscardReFly, marker.Action == LoadReconcileAction.Memory);
                Assert.False(marker.IsKnownGap, kind + " x ReFlyMarker");
            }
            // The only OwnerPartition cells are the rewind points'.
            foreach (LoadKind kind in AllKinds())
                foreach (LoadStateCategory category in AllCategories())
                {
                    if (LoadReconcilePolicy.Decide(kind, category).Action == LoadReconcileAction.OwnerPartition)
                        Assert.Equal(LoadStateCategory.RewindPoints, category);
                }
        }

        [Fact]
        public void StockPoolReferenceCells_InstallTheSavesCopyOnEveryKind()
        {
            // Committed-value rule plan 2.4: lastWritten and the counted rows
            // must describe the live pool of the same .sfs, so every load kind installs the
            // loaded node's copy. One cell per kind.
            foreach (LoadKind kind in AllKinds())
            {
                var d = LoadReconcilePolicy.Decide(kind, LoadStateCategory.StockPoolReference);
                Assert.Equal(LoadReconcileAction.Save, d.Action);
                Assert.False(d.IsKnownGap, kind + " x StockPoolReference");
                Assert.Contains("StockPoolReference.LoadFrom", d.Reason);
            }
            // The time-travel kinds name their authoritative re-baseline.
            foreach (LoadKind kind in new[] { LoadKind.PlainRewind, LoadKind.ReFlyStart, LoadKind.DiscardReFly })
                Assert.Contains("authoritative", LoadReconcilePolicy.Decide(kind, LoadStateCategory.StockPoolReference).Reason);
            Assert.Contains("DiscardReFlyHandler",
                LoadReconcilePolicy.Decide(LoadKind.DiscardReFly, LoadStateCategory.StockPoolReference).Reason);
            // Consumed early: the refined in-session kinds share one decision.
            Assert.True(LoadReconcilePolicy.IsConsumedEarly(LoadStateCategory.StockPoolReference));
            Assert.Equal(LoadReconcileAction.Save,
                LoadReconcilePolicy.DecideEarly(EarlyLoadKind.InSession, LoadStateCategory.StockPoolReference).Action);
            foreach (EarlyLoadKind early in new[]
                { EarlyLoadKind.Cold, EarlyLoadKind.PlainRewind, EarlyLoadKind.ReFlyStart, EarlyLoadKind.DiscardReFly })
            {
                Assert.Equal(LoadReconcileAction.Save,
                    LoadReconcilePolicy.DecideEarly(early, LoadStateCategory.StockPoolReference).Action);
            }
        }

        [Fact]
        public void RaceLinkCells_TakeTheLoadedSavesCopyOnEveryKind()
        {
            // Design 15.7: the race mark is identity fixed at creation, so every load kind takes
            // the loaded save's copy, one cell with one reason, and no cell is a known gap.
            foreach (LoadKind kind in AllKinds())
            {
                var d = LoadReconcilePolicy.Decide(kind, LoadStateCategory.RaceLink);
                Assert.Equal(LoadReconcileAction.Save, d.Action);
                Assert.False(d.IsKnownGap, kind + " x RaceLink");
                Assert.Equal(LoadReconcilePolicy.RaceLinkFromSave, d.Reason);
            }
            Assert.Contains("identity that never changes after creation; every load takes the loaded save's copy",
                LoadReconcilePolicy.RaceLinkFromSave);
            // The reason names the reader; a rename of either reds here.
            Assert.Contains(nameof(ParsekRaceScenario) + "." + nameof(ParsekRaceScenario.OnLoad),
                LoadReconcilePolicy.RaceLinkFromSave);
            Assert.Contains(nameof(RaceLinkCodec) + "." + nameof(RaceLinkCodec.TryRead),
                LoadReconcilePolicy.RaceLinkFromSave);
            // The race scenario's OnLoad sees no load kind, so the early decision is the same Save
            // for every early kind, InSession included.
            Assert.True(LoadReconcilePolicy.IsConsumedEarly(LoadStateCategory.RaceLink));
            foreach (EarlyLoadKind early in Enum.GetValues(typeof(EarlyLoadKind)).Cast<EarlyLoadKind>())
            {
                Assert.Equal(LoadReconcileAction.Save,
                    LoadReconcilePolicy.DecideEarly(early, LoadStateCategory.RaceLink).Action);
            }
            // The mark lives in its own scenario node, never among the PARSEK staging nodes.
            Assert.DoesNotContain(LoadStateCategory.RaceLink, LoadReconcilePolicy.StagingNodeCategories.Values);
        }

        /// <summary>The save's number, which the exchange raises to its own: no load kind lowers what was shared.</summary>
        [Fact]
        public void RaceSharedMarkCells_TakeTheLoadedSavesCopyOnEveryKind()
        {
            foreach (LoadKind kind in AllKinds())
            {
                var d = LoadReconcilePolicy.Decide(kind, LoadStateCategory.RaceSharedMark);
                Assert.Equal(LoadReconcileAction.Save, d.Action);
                Assert.False(d.IsKnownGap, kind + " x RaceSharedMark");
                Assert.Equal(LoadReconcilePolicy.RaceSharedMarkFromSave, d.Reason);
            }
            Assert.Contains(nameof(RaceSharedMark) + "." + nameof(RaceSharedMark.Load), LoadReconcilePolicy.RaceSharedMarkFromSave);
            Assert.Contains(nameof(RaceSyncDriver) + "." + nameof(RaceSyncDriver.OnSessionStart), LoadReconcilePolicy.RaceSharedMarkFromSave);
            Assert.True(LoadReconcilePolicy.IsConsumedEarly(LoadStateCategory.RaceSharedMark));
            Assert.DoesNotContain(LoadStateCategory.RaceSharedMark, LoadReconcilePolicy.StagingNodeCategories.Values);
        }

        /// <summary>Another save has another history; every other load goes on with the player's own (design 15.7).</summary>
        [Fact]
        public void RaceFactsCells_AreTheSavesOnAColdLoad_AndTheUnionElsewhere()
        {
            foreach (LoadKind kind in AllKinds())
            {
                var d = LoadReconcilePolicy.Decide(kind, LoadStateCategory.RaceFacts);
                Assert.Equal(kind == LoadKind.Cold ? LoadReconcileAction.Save : LoadReconcileAction.Union, d.Action);
                Assert.False(d.IsKnownGap, kind + " x RaceFacts");
                Assert.StartsWith(LoadReconcilePolicy.RaceFactsFromSave, d.Reason);
            }
            Assert.Contains(nameof(RaceFactsNode) + "." + nameof(RaceFactsNode.Load), LoadReconcilePolicy.RaceFactsFromSave);
            Assert.Contains(nameof(ParsekRaceBoot) + "." + nameof(ParsekRaceBoot.TakeFactsOfSave), LoadReconcilePolicy.RaceFactsFromSave);
            Assert.True(LoadReconcilePolicy.IsConsumedEarly(LoadStateCategory.RaceFacts));
            Assert.DoesNotContain(LoadStateCategory.RaceFacts, LoadReconcilePolicy.StagingNodeCategories.Values);
        }

        [Fact]
        public void QuickloadFlightColumn_IsDocumentedAsUnreachedByStockF9()
        {
            // Plan Phase 2 step 6: stock F9 is a save-file load and classifies Cold, so every
            // QuickloadFlight cell the prologue does not consume says so (the early cells are
            // shared with the other refined in-session kinds and say it on the enum member), and
            // every InSessionOther cell that once served an F9 says what still reaches it.
            int quickload = 0, other = 0;
            foreach (LoadStateCategory category in AllCategories())
            {
                if (LoadReconcilePolicy.IsConsumedEarly(category))
                    continue;
                string q = LoadReconcilePolicy.Decide(LoadKind.QuickloadFlight, category).Reason;
                Assert.EndsWith(LoadReconcilePolicy.QuickloadFlightUnreachedByStockF9, q);
                quickload++;
                string o = LoadReconcilePolicy.Decide(LoadKind.InSessionOther, category).Reason;
                Assert.EndsWith(LoadReconcilePolicy.InSessionOtherNoStockLoad, o);
                other++;
                Assert.DoesNotContain("an F9 at the Space Center", o);
            }
            Assert.Equal(12, quickload);
            Assert.Equal(12, other);
            // No other kind carries the notes.
            foreach (LoadKind kind in AllKinds())
            {
                if (kind == LoadKind.QuickloadFlight || kind == LoadKind.InSessionOther)
                    continue;
                foreach (LoadStateCategory category in AllCategories())
                {
                    string r = LoadReconcilePolicy.Decide(kind, category).Reason;
                    Assert.DoesNotContain(LoadReconcilePolicy.QuickloadFlightUnreachedByStockF9, r);
                    Assert.DoesNotContain(LoadReconcilePolicy.InSessionOtherNoStockLoad, r);
                }
            }
        }

        [Fact]
        public void KnownGaps_AreExactlyTheFiledDefects()
        {
            var ids = new HashSet<string>(StringComparer.Ordinal);
            foreach (LoadKind kind in AllKinds())
                foreach (LoadStateCategory category in AllCategories())
                {
                    var decision = LoadReconcilePolicy.Decide(kind, category);
                    if (decision.IsKnownGap)
                    {
                        ids.Add(decision.KnownGapTodoId);
                        // A gap is a cell some load path reaches today.
                        Assert.DoesNotContain("not reachable", decision.Reason);
                    }
                }

            // COLD-LOAD-INTO-OLDER-FLIGHT-SAVE-KEEPS-ABANDONED-FUTURE is fixed: a cold load reads
            // the save's own GAME_STATE node, so no cell is a known gap any more.
            Assert.Empty(ids);

            // No gap on a kind whose state another mechanism owns (the rewind carry, the bundle).
            foreach (LoadStateCategory category in AllCategories())
            {
                foreach (LoadKind owned in new[] { LoadKind.PlainRewind, LoadKind.ReFlyStart })
                    Assert.False(LoadReconcilePolicy.Decide(owned, category).IsKnownGap, owned + " x " + category);
            }
        }

        [Fact]
        public void Cold_GameStateCellsReadTheSaveNode()
        {
            // Plan 1.3 step 3: the cold load reads the save's GAME_STATE node (the external
            // files only for a save without it), after the session reset forgets memory.
            foreach (LoadStateCategory category in new[]
                {
                    LoadStateCategory.PendingScience,
                    LoadStateCategory.Milestones,
                })
            {
                var cold = LoadReconcilePolicy.Decide(LoadKind.Cold, category);
                Assert.Equal(LoadReconcileAction.Save, cold.Action);
                Assert.False(cold.IsKnownGap, "Cold x " + category);
                Assert.Contains("LoadGameStateFromNodeOrFiles", cold.Reason);
                Assert.Contains("ResetSaveScopedSessionState", cold.Reason);
            }

            var routes = LoadReconcilePolicy.Decide(LoadKind.Cold, LoadStateCategory.Routes);
            Assert.Equal(LoadReconcileAction.Save, routes.Action);
            // Route events persist with the routes in the PARSEK node, not in the ledger.
            Assert.Contains("RouteStore.LoadRoutesFrom", routes.Reason);
            Assert.Contains("ROUTE_EVENT_LOG", routes.Reason);
            Assert.Contains("GAME_STATE/PENDING_SCIENCE",
                LoadReconcilePolicy.Decide(LoadKind.Cold, LoadStateCategory.PendingScience).Reason);
            Assert.Contains("GAME_STATE/PARSEK_MILESTONES",
                LoadReconcilePolicy.Decide(LoadKind.Cold, LoadStateCategory.Milestones).Reason);
        }

        [Fact]
        public void Routes_EveryInSessionLoadReconcilesAtTheCutoff()
        {
            // ROUTE-STATE-NOT-RECONCILED-ON-F9-REVERT-DISCARD (fixed): the F9 quickload, the
            // stock revert and the Esc-menu Discard Re-fly load run the go-back rewind's
            // reconcile keyed to the loaded save (RouteLoadReconcile.ReconcileAtInSessionLoad);
            // every other in-session load runs it only when route state lies after the save.
            foreach (LoadKind kind in new[]
                { LoadKind.DiscardReFly, LoadKind.StockRevert, LoadKind.QuickloadFlight, LoadKind.InSessionOther })
            {
                var decision = LoadReconcilePolicy.Decide(kind, LoadStateCategory.Routes);
                Assert.Equal(LoadReconcileAction.ReconcileAtCutoff, decision.Action);
                Assert.False(decision.IsKnownGap, kind + " x Routes");
                Assert.Contains("RouteLoadReconcile.ReconcileAtInSessionLoad", decision.Reason);
                Assert.Contains("RetireFutureRouteActionsAtRewind", decision.Reason);
                Assert.Contains("ReconcileStoreAtRewind", decision.Reason);
            }
            Assert.Contains("route state lies after the loaded save",
                LoadReconcilePolicy.Decide(LoadKind.InSessionOther, LoadStateCategory.Routes).Reason);

            // The owners elsewhere keep their cells.
            Assert.Equal(LoadReconcileAction.Save,
                LoadReconcilePolicy.Decide(LoadKind.Cold, LoadStateCategory.Routes).Action);
            Assert.Equal(LoadReconcileAction.ReconcileAtCutoff,
                LoadReconcilePolicy.Decide(LoadKind.PlainRewind, LoadStateCategory.Routes).Action);
            Assert.Equal(LoadReconcileAction.Bundle,
                LoadReconcilePolicy.Decide(LoadKind.ReFlyStart, LoadStateCategory.Routes).Action);
        }

        [Fact]
        public void DiscardReFly_PendingScience_IsClearedBeforeTheLoad()
        {
            // RevertInterceptor.DiscardReFlyHandler clears it through the merge-dialog discard's
            // session-state half (ESC-DISCARD-REFLY-KEEPS-PENDING-SCIENCE-AND-LEDGER-TAGS, fixed).
            var decision = LoadReconcilePolicy.Decide(LoadKind.DiscardReFly, LoadStateCategory.PendingScience);
            Assert.Equal(LoadReconcileAction.Clear, decision.Action);
            Assert.False(decision.IsKnownGap);
            Assert.Contains("DiscardReFlyHandler", decision.Reason);
        }

        [Fact]
        public void EveryKnownGapNamesAnOpenTodoEntry()
        {
            string todoPath = Path.GetFullPath(Path.Combine(
                AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", "..",
                "docs", "dev", "todo-and-known-bugs.md"));
            Assert.True(File.Exists(todoPath), "todo file not found at " + todoPath);
            string[] lines = File.ReadAllLines(todoPath);

            var ids = new HashSet<string>(StringComparer.Ordinal);
            foreach (LoadKind kind in AllKinds())
                foreach (LoadStateCategory category in AllCategories())
                {
                    var decision = LoadReconcilePolicy.Decide(kind, category);
                    if (decision.IsKnownGap)
                        ids.Add(decision.KnownGapTodoId);
                }

            foreach (string id in ids)
            {
                bool open = lines.Any(l => l.StartsWith("## " + id + ":", StringComparison.Ordinal));
                bool struck = lines.Any(l => l.StartsWith("## ~~" + id + ":", StringComparison.Ordinal));
                Assert.True(open,
                    $"KnownGap '{id}' must head an open '## {id}:' entry in docs/dev/todo-and-known-bugs.md"
                    + (struck ? " - it is struck: the fix should have flipped its LoadReconcilePolicy cells" : ""));
            }
        }

        [Fact]
        public void KnownLoadInitiators_DeclareAtLeastOneKindAndACall()
        {
            foreach (var kv in LoadReconcilePolicy.KnownLoadInitiators)
            {
                Assert.True(kv.Value.CallCount > 0, kv.Key);
                Assert.NotNull(kv.Value.Kinds);
                Assert.NotEmpty(kv.Value.Kinds);
                Assert.False(string.IsNullOrWhiteSpace(kv.Value.Note), kv.Key);
                Assert.DoesNotContain("\\", kv.Key);
            }
        }

        // ---- DiscardReFlyLoadIntent ----

        [Fact]
        public void DiscardIntent_ArmThenConsume_OnceOnly()
        {
            DiscardReFlyLoadIntent.Arm(RevertTarget.Launch, "sess-1");
            Assert.True(DiscardReFlyLoadIntent.IsArmed);
            Assert.Contains(logLines, l => l.Contains("[LoadPolicy]")
                && l.Contains("DiscardReFly load intent armed target=Launch sess=sess-1 expectedScene=SPACECENTER"));

            Assert.True(DiscardReFlyLoadIntent.TryConsume(GameScenes.SPACECENTER, "test", out RevertTarget target, out _));
            Assert.Equal(RevertTarget.Launch, target);
            Assert.False(DiscardReFlyLoadIntent.IsArmed);
            Assert.Contains(logLines, l => l.Contains("[LoadPolicy]")
                && l.Contains("DiscardReFly load intent consumed at test: target=Launch sess=sess-1 scene=SPACECENTER"));

            // One-shot: the next load is not the discard's.
            Assert.False(DiscardReFlyLoadIntent.TryConsume(GameScenes.SPACECENTER, "test", out _, out _));
        }

        [Fact]
        public void DiscardIntent_ConsumeLine_SaysWhetherTheLoadLandedOnTheRewindPoint()
        {
            DiscardReFlyLoadIntent.Arm(RevertTarget.Launch, "sess-1", 1234.5);
            Assert.True(DiscardReFlyLoadIntent.TryConsume(GameScenes.SPACECENTER, "test", out _, out _, 1234.5));
            Assert.Contains(logLines, l => l.Contains("DiscardReFly load intent consumed at test:")
                && l.Contains("rpSaveUT=1234.50 loadedUT=1234.50 landedAtRewindPoint=true"));

            // A landing at the session's last persistent write (an F9 later in the attempt).
            DiscardReFlyLoadIntent.Arm(RevertTarget.Launch, "sess-2", 1234.5);
            Assert.True(DiscardReFlyLoadIntent.TryConsume(GameScenes.SPACECENTER, "test", out _, out _, 1300.0));
            Assert.Contains(logLines, l => l.Contains("sess=sess-2")
                && l.Contains("landedAtRewindPoint=false"));

            // No clock passed: unknown, and the next arm starts clean.
            DiscardReFlyLoadIntent.Arm(RevertTarget.Launch, "sess-3");
            Assert.True(DiscardReFlyLoadIntent.TryConsume(GameScenes.SPACECENTER, "test", out _, out _));
            Assert.Contains(logLines, l => l.Contains("sess=sess-3")
                && l.Contains("rpSaveUT=NaN loadedUT=NaN landedAtRewindPoint=unknown"));
        }

        [Theory]
        [InlineData(100.0, 100.0, "true")]
        [InlineData(100.0, 100.9, "true")]
        [InlineData(100.0, 98.5, "false")]
        [InlineData(100.0, 160.0, "false")]
        [InlineData(double.NaN, 100.0, "unknown")]
        [InlineData(100.0, double.NaN, "unknown")]
        public void LandedAtRewindPointToken_Pure(double rpUT, double loadedUT, string expected)
        {
            Assert.Equal(expected, DiscardReFlyLoadIntent.LandedAtRewindPointToken(rpUT, loadedUT));
        }

        [Fact]
        public void DiscardIntent_PrelaunchTargetsTheEditor()
        {
            Assert.Equal(GameScenes.EDITOR, DiscardReFlyLoadIntent.ExpectedSceneFor(RevertTarget.Prelaunch));
            Assert.Equal(GameScenes.SPACECENTER, DiscardReFlyLoadIntent.ExpectedSceneFor(RevertTarget.Launch));

            DiscardReFlyLoadIntent.Arm(RevertTarget.Prelaunch, "sess-2");
            Assert.True(DiscardReFlyLoadIntent.TryConsume(GameScenes.EDITOR, "test", out RevertTarget target, out _));
            Assert.Equal(RevertTarget.Prelaunch, target);
        }

        [Fact]
        public void DiscardIntent_LoadInAnotherScene_IsDroppedAsStale()
        {
            DiscardReFlyLoadIntent.Arm(RevertTarget.Launch, "sess-3");

            Assert.False(DiscardReFlyLoadIntent.TryConsume(GameScenes.FLIGHT, "test", out _, out _));
            Assert.False(DiscardReFlyLoadIntent.IsArmed);
            Assert.Contains(logLines, l => l.Contains("[LoadPolicy]") && l.Contains("[WARN]")
                && l.Contains("DiscardReFly load intent dropped as stale at test: target=Launch sess=sess-3 "
                    + "expectedScene=SPACECENTER loadedScene=FLIGHT"));
        }

        [Fact]
        public void DiscardIntent_Clear_DropsItAndLogs()
        {
            DiscardReFlyLoadIntent.Clear("nothing-yet");
            Assert.Contains(logLines, l => l.Contains("[LoadPolicy]")
                && l.Contains("clear requested reason=nothing-yet: nothing armed"));

            DiscardReFlyLoadIntent.Arm(RevertTarget.Launch, "sess-4");
            DiscardReFlyLoadIntent.Clear("DiscardReFly:scene-dispatch-failed");
            Assert.False(DiscardReFlyLoadIntent.IsArmed);
            Assert.Contains(logLines, l => l.Contains("[LoadPolicy]")
                && l.Contains("DiscardReFly load intent cleared reason=DiscardReFly:scene-dispatch-failed target=Launch sess=sess-4"));
            Assert.False(DiscardReFlyLoadIntent.TryConsume(GameScenes.SPACECENTER, "test", out _, out _));
        }

        [Fact]
        public void DiscardIntent_ReArmWhileArmed_Warns()
        {
            DiscardReFlyLoadIntent.Arm(RevertTarget.Launch, "sess-old");
            DiscardReFlyLoadIntent.Arm(RevertTarget.Prelaunch, "sess-new");
            Assert.Contains(logLines, l => l.Contains("[LoadPolicy]") && l.Contains("[WARN]")
                && l.Contains("re-armed before the previous one was consumed: previous target=Launch sess=sess-old"));
            Assert.Equal(RevertTarget.Prelaunch, DiscardReFlyLoadIntent.ArmedTarget);
        }

        [Fact]
        public void DiscardIntent_ResetForTesting_AndTheStoreReset_ClearIt()
        {
            DiscardReFlyLoadIntent.Arm(RevertTarget.Launch, "sess-5");
            DiscardReFlyLoadIntent.ResetForTesting();
            Assert.False(DiscardReFlyLoadIntent.IsArmed);

            DiscardReFlyLoadIntent.Arm(RevertTarget.Launch, "sess-6");
            RecordingStore.ResetForTesting();
            Assert.False(DiscardReFlyLoadIntent.IsArmed);
        }
    }
}
