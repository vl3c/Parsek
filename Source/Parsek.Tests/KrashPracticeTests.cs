using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Parsek.Patches;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// KRASH practice flights, the pure half (design-teleport-test-mode.md 14): KRASH's flag, the
    /// marker's cause, the notices, the editor clock, and the price as one cost per practice. The
    /// stand-ins carry the shapes of KRASH 0.5.34.2. Todo KRASH-PRACTICE-JOINS-THE-TIMELINE.
    /// </summary>
    [Collection("Sequential")]
    public class KrashPracticeTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();

        public KrashPracticeTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.VerboseOverrideForTesting = true;
            Reset();
        }

        public void Dispose()
        {
            Reset();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        private static void Reset()
        {
            OffTimelineMode.ResetForTesting();
            KrashCompat.ResetForTesting();
            ModMoneyScope.ResetForTesting();
            LedgerOrchestrator.ResetForTesting();
            Ledger.ResetForTesting();
        }

        // ---- KRASH's flag ----

        [Theory]
        [InlineData("True", true)]
        [InlineData(" true ", true)]
        [InlineData("False", false)]
        [InlineData("yes", false)]
        [InlineData("", false)]
        [InlineData(null, false)]
        public void IsRunning_ReadsKrashsOwnFlag(string value, bool expected)
        {
            var node = new ConfigNode("SCENARIO");
            if (value != null)
                node.AddValue("shelterSimulationActive", value);
            Assert.Equal(expected, KrashPractice.IsRunning(node));
        }

        [Fact]
        public void IsRunning_OnlyKrashsModuleCounts()
        {
            Assert.False(KrashPractice.IsRunning((ConfigNode)null));
            Assert.False(KrashPractice.IsRunning((IList<ProtoScenarioModule>)null));
            var other = Proto("OtherMod", true);
            Assert.False(KrashPractice.IsRunning(new List<ProtoScenarioModule> { null, other }));
            Assert.False(KrashPractice.IsRunning(new List<ProtoScenarioModule> { other, Proto("KRASHPersistent", false) }));
            Assert.True(KrashPractice.IsRunning(new List<ProtoScenarioModule> { other, Proto("KRASHPersistent", true) }));
        }

        private static ProtoScenarioModule Proto(string name, bool active)
        {
            var node = new ConfigNode("SCENARIO");
            node.AddValue("name", name);
            node.AddValue("scene", "5");
            node.AddValue("shelterSimulationActive", active);
            return new ProtoScenarioModule(node);
        }

        // ---- the state ----

        [Theory]
        // marked, entry, active, current, expected
        [InlineData(false, false, null, "a", "EnterPractice")]
        [InlineData(false, false, "a", "a", "EnterPractice")]
        [InlineData(false, false, "b", "a", "EnterPractice")]
        [InlineData(true, false, null, "a", "StayOffAnnounce")]
        [InlineData(true, false, "a", "a", "StayOffQuiet")]
        [InlineData(false, true, null, "a", "EnterFromTeleport")]
        public void DecideLoad_WhileAPracticeRuns(bool marked, bool entry, string active, string current, string expected)
        {
            Assert.Equal(expected, OffTimelineMode.DecideLoad(marked, entry, active, current, true).ToString());
        }

        // catches: a practice marker read as a teleport's (wrong save named), or a teleport marker
        // of an older build changed by the new key.
        [Fact]
        public void TheMarker_CarriesItsCause_AndATeleportsIsUnchanged()
        {
            ConfigNode practice = OffTimelineMode.BuildMarkerOnlyNode(null, 12.5, OffTimelineCause.Practice);
            Assert.Equal("practice", practice.GetValue("offTimelineCause"));
            Assert.Equal(OffTimelineCause.Practice, OffTimelineMode.ReadCause(practice));
            Assert.True(OffTimelineMode.TryReadMarker(practice, out string returnSave, out double since));
            Assert.Equal("KRASHRevert", returnSave);
            Assert.Equal(12.5, since);
            practice.RemoveValue(OffTimelineMode.ReturnSaveKey);
            OffTimelineMode.TryReadMarker(practice, out returnSave, out since);
            Assert.Equal("KRASHRevert", returnSave);

            ConfigNode teleport = OffTimelineMode.BuildMarkerOnlyNode(null, 12.5);
            Assert.Null(teleport.GetValue("offTimelineCause"));
            Assert.Equal(OffTimelineCause.Teleport, OffTimelineMode.ReadCause(teleport));
            teleport.AddValue("offTimelineCause", "something a later build writes");
            Assert.Equal(OffTimelineCause.Teleport, OffTimelineMode.ReadCause(teleport));
            Assert.Equal(OffTimelineCause.Teleport, OffTimelineMode.ReadCause(null));
        }

        // catches: the word that a practice is over said during it, twice, or for a teleport.
        [Fact]
        public void PracticeOver_IsAnnouncedOncePerStay()
        {
            Assert.False(OffTimelineMode.ShouldAnnouncePracticeOver(false));
            OffTimelineMode.Enter("a", null, 1, "test");
            Assert.False(OffTimelineMode.ShouldAnnouncePracticeOver(false));
            OffTimelineMode.Enter("a", null, 1, "test", OffTimelineCause.Practice);
            Assert.False(OffTimelineMode.ShouldAnnouncePracticeOver(true));
            Assert.True(OffTimelineMode.ShouldAnnouncePracticeOver(false));
            Assert.False(OffTimelineMode.ShouldAnnouncePracticeOver(false));
            OffTimelineMode.Enter("a", null, 1, "test", OffTimelineCause.Practice);
            Assert.True(OffTimelineMode.ShouldAnnouncePracticeOver(false));
        }

        [Fact]
        public void ANotice_IsStale_OnceTheStateMovedOn()
        {
            OffTimelineMode.Enter("a", null, 1, "test", OffTimelineCause.Practice);
            int first = OffTimelineMode.TakeNoticeSerial();
            Assert.True(OffTimelineMode.IsNoticeCurrent(first));
            int second = OffTimelineMode.TakeNoticeSerial();
            Assert.False(OffTimelineMode.IsNoticeCurrent(first));
            Assert.True(OffTimelineMode.IsNoticeCurrent(second));
            OffTimelineMode.Clear("test");
            Assert.False(OffTimelineMode.IsNoticeCurrent(second));
            OffTimelineMode.Enter("a", null, 1, "test", OffTimelineCause.Practice);
            Assert.False(OffTimelineMode.IsNoticeCurrent(second));
        }

        [Fact]
        public void PracticeNotice_NamesKrashsSaveOnlyWhileItExists()
        {
            Assert.Equal("Parsek is off in this save (it was made during a KRASH practice flight). Load 'KRASHRevert'"
                + " or an older save to return to your timeline.", OffTimelineMode.FormatPracticeNotice(null, true));
            Assert.Equal("Parsek is off in this save (it was made during a KRASH practice flight). Load any save"
                + " from before the practice to return to your timeline.",
                OffTimelineMode.FormatPracticeNotice("KRASHRevert", false));
            Assert.Contains("(a KRASH practice flight)", OffTimelineMode.FormatGateLogLine(
                "a", null, GameScenes.FLIGHT, "x", OffTimelineCause.Practice));
        }

        // catches: the collector taking the timeline's files for orphans when the only save left in
        // the folder was made during a practice (KSP crashed, KRASH's save deleted).
        [Fact]
        public void APracticeSave_StillNamesTheTimelinesFiles()
        {
            var loaded = new ConfigNode("SCENARIO");
            ConfigNode tree = loaded.AddNode("RECORDING_TREE");
            tree.AddValue("id", "tree_1");
            ConfigNode recording = tree.AddNode("RECORDING");
            recording.AddValue("recordingId", "rec_held");
            recording.AddValue("rewindSave", "parsek_rw_held");
            loaded.AddNode("REWIND_POINTS").AddNode("POINT").AddValue("rewindPointId", "rp_held");
            SaveReferences unmarked = Scan(loaded);
            SaveReferences marked = Scan(OffTimelineMode.BuildMarkedNode(loaded, null, 1.0, OffTimelineCause.Practice));

            Assert.Contains("rec_held", marked.RecordingIds);
            Assert.Equal(unmarked.RecordingIds.OrderBy(s => s), marked.RecordingIds.OrderBy(s => s));
            Assert.NotEmpty(unmarked.RewindPointIds);
            Assert.Equal(unmarked.RewindPointIds.OrderBy(s => s), marked.RewindPointIds.OrderBy(s => s));
            Assert.NotEmpty(unmarked.RewindSaveNames);
            Assert.Equal(unmarked.RewindSaveNames.OrderBy(s => s), marked.RewindSaveNames.OrderBy(s => s));
        }

        private static SaveReferences Scan(ConfigNode parsek)
        {
            var game = new ConfigNode("GAME");
            ConfigNode scenario = game.AddNode("SCENARIO");
            scenario.AddValue("name", "ParsekScenario");
            ParsekScenario.CopyInertPassthroughNode(parsek, scenario);
            Assert.True(SaveReferenceScanner.TryScan(new StringReader(game.ToString()), out var refs, out string failure),
                "scan failed: " + failure);
            return refs;
        }

        // ---- the editor's clock ----

        [Theory]
        [InlineData(GameScenes.EDITOR, 640.5, 5000.0, 640.5)]
        [InlineData(GameScenes.EDITOR, 0.0, 5000.0, 0.0)]
        [InlineData(GameScenes.EDITOR, 640.5, 640.5, double.NaN)]
        [InlineData(GameScenes.EDITOR, double.NaN, 5000.0, double.NaN)]
        [InlineData(GameScenes.EDITOR, -1.0, 5000.0, double.NaN)]
        [InlineData(GameScenes.SPACECENTER, 640.5, 5000.0, double.NaN)]
        [InlineData(GameScenes.FLIGHT, 640.5, 5000.0, double.NaN)]
        public void ResolveEditorClock_Table(GameScenes scene, double saveUT, double clockUT, double expected)
        {
            Assert.Equal(expected, KrashPractice.ResolveEditorClock(scene, saveUT, clockUT));
        }

        // catches: a line in the player's log at every visit of the VAB for the moment between a save and its load.
        [Theory]
        [InlineData(410.0, "[VERBOSE][OffTimeline]")]
        [InlineData(420.0, "[INFO][OffTimeline]")]
        public void RestoreEditorClock_IsQuietAboutAMoment(double clockUT, string level)
        {
            Planetarium prior = Planetarium.fetch;
            bool? priorVerbose = ParsekLog.VerboseOverrideForTesting;
            try
            {
                ParsekLog.VerboseOverrideForTesting = true;
                Planetarium clock = BackgroundRecorderCharacterizationSupport.Alive<Planetarium>();
                clock.time = clockUT;
                Planetarium.fetch = clock;
                KrashPractice.RestoreEditorClock(GameScenes.EDITOR, 409.75);
                Assert.Equal(409.75, clock.time);
                Assert.Contains(logLines, l => l.Contains(level) && l.Contains("Editor clock put back to the loaded save's: "));
            }
            finally
            {
                ParsekLog.VerboseOverrideForTesting = priorVerbose;
                Planetarium.fetch = prior;
            }
        }

        // catches: the late clock left standing under KSPCommunityFixes, whose prefix makes
        // GetUniversalTime answer from the loaded save in the editor (run 2026-12-29_1548).
        [Fact]
        public void RestoreEditorClock_SeesTheClockItselfWhenGetUniversalTimeAnswersFromTheSave()
        {
            Planetarium prior = Planetarium.fetch;
            var harmony = new HarmonyLib.Harmony("parsek.tests.krash-editor-clock");
            try
            {
                Planetarium clock = BackgroundRecorderCharacterizationSupport.Alive<Planetarium>();
                clock.time = 1500.0;
                Planetarium.fetch = clock;
                harmony.Patch(typeof(Planetarium).GetMethod(nameof(Planetarium.GetUniversalTime)),
                    prefix: new HarmonyLib.HarmonyMethod(typeof(KrashPracticeTests), nameof(AnswerFromTheSave)));

                KrashPractice.RestoreEditorClock(GameScenes.EDITOR, 409.75);

                Assert.Equal(409.75, clock.time);
                Assert.Contains(logLines, l => l.Contains("[INFO][OffTimeline]")
                    && l.Contains("Editor clock put back to the loaded save's: 1500.00 -> 409.75"));
            }
            finally
            {
                harmony.UnpatchAll("parsek.tests.krash-editor-clock");
                Planetarium.fetch = prior;
            }
        }

        private static bool AnswerFromTheSave(ref double __result)
        {
            __result = 409.75;
            return false;
        }

        // ---- the price ----

#pragma warning disable CS0649
        private class PersistentShape { public bool shelterSimulationActive; }
        private class ShelterShape
        {
            public static PersistentShape persistent;
            public static double simCost { get; set; }
            public static double startingFunds { get; set; }
            public static float simSetupCost { get; set; }
        }
        private class ChangedShape
        {
            public static PersistentShape persistent;
            public static float simCost { get; set; }
            public static double startingFunds { get; set; }
            public static float simSetupCost { get; set; }
        }
#pragma warning restore CS0649

        [Fact]
        public void ReadPrice_ReadsKrashsStatics()
        {
            Assert.Equal(0.0, KrashCompat.ReadPrice().Total); // not resolved: nothing to name
            Assert.True(KrashCompat.Resolve(typeof(ShelterShape)));
            ShelterShape.persistent = new PersistentShape { shelterSimulationActive = true };
            ShelterShape.simCost = 1200.25;
            ShelterShape.simSetupCost = 300f;
            ShelterShape.startingFunds = 25000.5;
            KrashCompat.Price price = KrashCompat.ReadPrice();
            Assert.Equal(1500.25, price.Total);
            Assert.Equal(25000.5, price.fundsAtStart);
            Assert.True(price.practiceRunning);
            ShelterShape.persistent.shelterSimulationActive = false;
            Assert.False(KrashCompat.ReadPrice().practiceRunning);
            ShelterShape.persistent = null;
            Assert.True(KrashCompat.ReadPrice().practiceRunning);
        }

        [Fact]
        public void Resolve_OfAnotherShape_Warns_AndReadsNothing()
        {
            Assert.False(KrashCompat.Resolve(typeof(ChangedShape)));
            Assert.False(KrashCompat.Resolve(null));
            Assert.Contains(logLines, l => l.Contains("[WARN][Krash]"));
        }

        // KRASH's own condition (KRASH.cs, Update): a price, no practice, funds as at the start.
        [Theory]
        [InlineData(1200, 300, false, 25000, 25000, true)]
        [InlineData(0, 300, false, 25000, 25000, true)]
        [InlineData(0, 0, false, 25000, 25000, false)]
        [InlineData(1200, 300, true, 25000, 25000, false)]
        [InlineData(1200, 300, false, 25000, 25000.01, false)]
        public void WillCharge_IsKrashsOwnCondition(double flight, double setup, bool running,
            double atStart, double now, bool expected)
        {
            var price = new KrashCompat.Price
            { flight = flight, setup = setup, practiceRunning = running, fundsAtStart = atStart };
            Assert.Equal(expected, KrashCompat.WillCharge(price, now));
        }

        // KRASH takes the price in two calls under stock's Any reason, which files a gain as
        // nameless income and leaves a loss to the pool adjustment.
        [Fact]
        public void TheScope_FilesBothCallsAsOneNamedCost_AndCloses()
        {
            KrashCompat.Charge charge = KrashCompat.OpenFor(1500.25, "p1");
            string reason = ModMoneyScope.ReasonFor(TransactionReasons.Any, -300.0);
            Assert.Equal("KRASH: practice flight [p1]", reason);
            LiveOnlyIncome.CaptureModQuery(new StrategyConversionQuery { InputFunds = -300f }, 640.5, reason);
            LiveOnlyIncome.CaptureModQuery(new StrategyConversionQuery { InputFunds = -1200.25f }, 640.5, reason);
            KrashCompat.Close(charge);
            KrashCompat.Close(default(KrashCompat.Charge));

            Assert.Null(ModMoneyScope.CurrentReason);
            List<GameAction> rows = Ledger.Actions.Where(a => a.Type == GameActionType.FundsSpending).ToList();
            Assert.Equal(2, rows.Count);
            Assert.Equal(1500.25, rows.Sum(r => (double)r.FundsSpent), 3);
            Assert.All(rows, r => Assert.True(FundsModule.IsFundsCostRow(r)));
            Assert.Equal("KRASH: practice flight", ModMoneyScope.DisplayReason(rows[0].IncomeReason));
            Assert.Contains(logLines, l => l.Contains("[INFO][Krash]") && l.Contains("price 1500.25"));
        }

        // Reserved money: KRASH asks nobody and the price is paid when Parsek hears of it, so it
        // counts in full, the committed purchase after it stands, and only what the player can
        // still spend shrinks (here to nothing, with 10000 to earn before the purchase).
        [Fact]
        public void ThePrice_ThatEatsReservedMoney_StaysPaid_AndNothingIsLeftToSpend()
        {
            var funds = new FundsModule();
            var modules = new RecalculationModuleSet();
            modules.Register(funds, RecalculationModuleSet.ModuleTier.SecondTier);
            GameAction price = LiveOnlyIncome.BuildChangeRow(StockPool.Funds, -30000, 100, KrashCompat.PriceReason("p1"));
            var later = new GameAction
            { UT = 500, Type = GameActionType.FundsSpending, FundsSpent = 80000f, FundsSpendingSource = FundsSpendingSource.Other };
            var seed = new GameAction { UT = 0, Type = GameActionType.FundsInitial, InitialFunds = 100000f };

            RecalculationEngine.Recalculate(modules, new List<GameAction> { seed, price, later }, 100.0);
            Assert.Equal(70000.0, funds.GetRunningBalance(), 3);
            Assert.Equal(0.0, funds.GetAvailableFunds(), 3);
            Assert.Equal(-10000.0, funds.GetProjectionMinBalance(), 3);

            RecalculationEngine.Recalculate(modules, new List<GameAction> { seed, price, later }, null);
            Assert.Equal(-10000.0, funds.GetRunningBalance(), 3);
        }

        // Two practices of one ship cost the same; a rewind between them must not make them one.
        [Fact]
        public void TwoPractices_AreTwoCosts_AlsoAcrossARewind()
        {
            GameAction before = LiveOnlyIncome.BuildChangeRow(StockPool.Funds, -500, 100, KrashCompat.PriceReason("p1"));
            GameAction after = LiveOnlyIncome.BuildChangeRow(StockPool.Funds, -500, 70, KrashCompat.PriceReason("p2"));
            before.CaptureSequence = 5;
            after.CaptureSequence = 12;
            var breaks = new List<TimelineBreak> { new TimelineBreak { CaptureHighWater = 10, UT = 50, Kind = "PlainRewind" } };
            Assert.Empty(LiveOnlyIncome.DecideAbsorb(
                RecalculationEngine.SortActions(new List<GameAction> { before, after }), breaks, 1));
        }
    }
}
