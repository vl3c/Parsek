using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using Parsek.Patches;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The teleport test mode (docs/dev/design-teleport-test-mode.md): the entry refusal table,
    /// the off-timeline marker and its load decisions, the game-mode gate's third inert reason,
    /// the inert OnSave's no-stash guard, the cold reason of the return, the hook scope decision,
    /// the entry intent and the replay step.
    /// </summary>
    [Collection("Sequential")]
    public class CheatTeleportTestModeTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();
        private readonly List<string> screenMessages = new List<string>();

        public CheatTeleportTestModeTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.ScreenMessageSinkForTesting = (text, seconds) => screenMessages.Add(text);
            ParsekGameModeGate.ResetForTesting();
            CheatTeleportTestMode.ResetForTesting();
            CheatTeleportPlayerScope.ResetForTesting();
        }

        public void Dispose()
        {
            ParsekGameModeGate.ResetForTesting();
            CheatTeleportTestMode.ResetForTesting();
            CheatTeleportPlayerScope.ResetForTesting();
            ParsekLog.ResetTestOverrides();
        }

        // ------------------------------------------------------------ entry refusal

        private static TeleportEntryFacts ClearFacts()
        {
            return new TeleportEntryFacts { InFlightWithVessel = true, ClearToSave = true };
        }

        [Fact]
        public void DecideEntryRefusal_NothingInTheWay_IsNone()
        {
            Assert.Equal(TeleportEntryRefusal.None, CheatTeleportTestMode.DecideEntryRefusal(ClearFacts()));
        }

        [Theory]
        [InlineData("NotInFlight", "NotInFlight")]
        [InlineData("ReFly", "ReFly")]
        [InlineData("Rewatch", "Rewatch")]
        [InlineData("FarWatch", "FarWatch")]
        [InlineData("TimeJump", "TimeJumpPlacing")]
        [InlineData("MergeDialog", "MergeQuestion")]
        [InlineData("PendingTree", "MergeQuestion")]
        [InlineData("Journal", "MergeJournal")]
        [InlineData("Restore", "TreeRestore")]
        [InlineData("Batch", "TestBatch")]
        [InlineData("NotClearToSave", "NotClearToSave")]
        public void DecideEntryRefusal_EachFact_RefusesWithItsReason(string fact, string expectedName)
        {
            var expected = (TeleportEntryRefusal)Enum.Parse(typeof(TeleportEntryRefusal), expectedName);
            TeleportEntryFacts f = ClearFacts();
            switch (fact)
            {
                case "NotInFlight": f.InFlightWithVessel = false; break;
                case "ReFly": f.ReFlyActive = true; break;
                case "Rewatch": f.RewatchActive = true; break;
                case "FarWatch": f.FarWatchOrDrone = true; break;
                case "TimeJump": f.TimeJumpPlacementPending = true; break;
                case "MergeDialog": f.MergeDialogPending = true; break;
                case "PendingTree": f.PendingTree = true; break;
                case "Journal": f.MergeJournalUnfinished = true; break;
                case "Restore": f.RestoringActiveTree = true; break;
                case "Batch": f.TestBatchRunning = true; break;
                case "NotClearToSave": f.ClearToSave = false; break;
            }
            Assert.Equal(expected, CheatTeleportTestMode.DecideEntryRefusal(f));
        }

        [Fact]
        public void DecideEntryRefusal_SeveralFacts_TheReFlyWinsOverLaterOnes()
        {
            TeleportEntryFacts f = ClearFacts();
            f.ReFlyActive = true;
            f.TestBatchRunning = true;
            f.ClearToSave = false;
            Assert.Equal(TeleportEntryRefusal.ReFly, CheatTeleportTestMode.DecideEntryRefusal(f));
        }

        [Fact]
        public void RefusalMessage_EveryRefusalHasOneLine_NoneHasNone()
        {
            Assert.Null(CheatTeleportTestMode.RefusalMessage(TeleportEntryRefusal.None));
            var seen = new HashSet<string>();
            foreach (TeleportEntryRefusal r in Enum.GetValues(typeof(TeleportEntryRefusal)))
            {
                if (r == TeleportEntryRefusal.None)
                    continue;
                string message = CheatTeleportTestMode.RefusalMessage(r);
                Assert.False(string.IsNullOrEmpty(message), r.ToString());
                Assert.DoesNotContain("\n", message);
                Assert.StartsWith("Teleport", message);
                Assert.True(seen.Add(message), "duplicate message for " + r);
            }
        }

        [Fact]
        public void ConfirmMessage_NamesTheReturnSaveAndWhatIsNotRecorded()
        {
            string body = CheatTeleportTestMode.BuildConfirmMessage(quickloadAllowed: true);
            Assert.Contains("'" + OffTimelineMode.ReturnSaveName + "'", body);
            foreach (string item in new[] { "flight data", "milestones", "funds", "science", "reputation",
                "contracts", "kerbal changes" })
                Assert.Contains(item, body);
            Assert.Equal("Teleport and leave the Parsek timeline?", CheatTeleportTestMode.ConfirmDialogTitle);
            Assert.StartsWith("Parsek", CheatTeleportTestMode.ConfirmDialogName);
            Assert.DoesNotContain("quickload", body);
        }

        // catches: the question pointing at a save a Hard game refuses to load, or saying so in a
        // game that loads it (owner, 2026-12-29).
        [Fact]
        public void ConfirmMessage_QuickloadOff_SaysToAllowItFirst()
        {
            string body = CheatTeleportTestMode.BuildConfirmMessage(quickloadAllowed: false);
            Assert.StartsWith(CheatTeleportTestMode.BuildConfirmMessage(quickloadAllowed: true), body);
            Assert.EndsWith("\n\nThis game does not allow quickloading: turn it on in the difficulty options first,"
                + " or the game will not load that save.", body);
        }

        // ------------------------------------------------------------ marker node

        [Fact]
        public void MarkedNode_RoundTrips_KeysAndTheHeldTimeline()
        {
            var loaded = new ConfigNode("SCENARIO");
            loaded.AddValue("name", "ParsekScenario");
            loaded.AddValue("scene", "5, 7, 8");
            loaded.AddValue("parsekSaveFormat", "2");
            loaded.AddNode("RECORDING_TREE").AddNode("RECORDING").AddValue("recordingId", "rec_1");

            ConfigNode marked = OffTimelineMode.BuildMarkedNode(loaded, OffTimelineMode.ReturnSaveName, 12345.678);

            Assert.True(OffTimelineMode.IsMarked(marked));
            Assert.False(OffTimelineMode.IsMarked(loaded));
            Assert.Null(marked.GetValue("parsekSaveFormat")); // the timeline is held, never top level
            Assert.True(OffTimelineMode.TryReadMarker(marked, out string returnSave, out double since));
            Assert.Equal(OffTimelineMode.ReturnSaveName, returnSave);
            Assert.Equal(12345.678, since);
            ConfigNode held = marked.GetNode(OffTimelineMode.HeldNodeName);
            Assert.NotNull(held);
            Assert.Equal("2", held.GetValue("parsekSaveFormat"));
            Assert.Null(held.GetValue("name"));
            Assert.Null(held.GetValue("scene"));
            Assert.Equal("rec_1", held.GetNode("RECORDING_TREE").GetNode("RECORDING").GetValue("recordingId"));

            // Through the inert pass-through copy (what every later save writes) and back.
            var saved = new ConfigNode("SCENARIO");
            saved.AddValue("name", "ParsekScenario");
            ParsekScenario.CopyInertPassthroughNode(marked, saved);
            Assert.True(OffTimelineMode.TryReadMarker(saved, out string again, out double sinceAgain));
            Assert.Equal(OffTimelineMode.ReturnSaveName, again);
            Assert.Equal(12345.678, sinceAgain);
            Assert.Single(saved.GetNodes(OffTimelineMode.HeldNodeName));
        }

        [Fact]
        public void MarkerOnlyNode_WritesTheSinceUtInvariant()
        {
            CultureInfo previous = Thread.CurrentThread.CurrentCulture;
            try
            {
                Thread.CurrentThread.CurrentCulture = new CultureInfo("de-DE");
                ConfigNode node = OffTimelineMode.BuildMarkerOnlyNode(null, 150.25);
                Assert.Equal("150.25", node.GetValue(OffTimelineMode.SinceUtKey));
                Assert.Equal(OffTimelineMode.ReturnSaveName, node.GetValue(OffTimelineMode.ReturnSaveKey));
                Assert.True(OffTimelineMode.TryReadMarker(node, out _, out double since));
                Assert.Equal(150.25, since);
            }
            finally
            {
                Thread.CurrentThread.CurrentCulture = previous;
            }
        }

        [Fact]
        public void IsMarked_OnlyTrueCounts()
        {
            var node = new ConfigNode("SCENARIO");
            Assert.False(OffTimelineMode.IsMarked(node));
            node.AddValue(OffTimelineMode.MarkerKey, "False");
            Assert.False(OffTimelineMode.IsMarked(node));
            node.SetValue(OffTimelineMode.MarkerKey, "true");
            Assert.True(OffTimelineMode.IsMarked(node));
            Assert.False(OffTimelineMode.IsMarked(null));
        }

        [Fact]
        public void SaveReferenceScanner_CountsRecordingsHeldUnderTheMarker()
        {
            var loaded = new ConfigNode("SCENARIO");
            var tree = loaded.AddNode("RECORDING_TREE");
            tree.AddValue("id", "tree_1");
            tree.AddNode("RECORDING").AddValue("recordingId", "rec_held");
            var points = loaded.AddNode("REWIND_POINTS");
            var point = points.AddNode("POINT");
            point.AddValue("rewindPointId", "rp_held");
            ConfigNode marked = OffTimelineMode.BuildMarkedNode(loaded, null, 1.0);

            var game = new ConfigNode("GAME");
            var scenario = game.AddNode("SCENARIO");
            scenario.AddValue("name", "ParsekScenario");
            ParsekScenario.CopyInertPassthroughNode(marked, scenario);
            string text = "GAME\n{\n\tSCENARIO\n\t{\n" + Indent(ScenarioBody(scenario)) + "\t}\n}\n";

            Assert.True(SaveReferenceScanner.TryScan(new StringReader(text), out var refs, out string failure),
                "scan failed: " + failure);
            Assert.Contains("rec_held", refs.RecordingIds);
        }

        private static string ScenarioBody(ConfigNode node)
        {
            var sb = new System.Text.StringBuilder();
            WriteBody(node, sb, 0);
            return sb.ToString();
        }

        private static void WriteBody(ConfigNode node, System.Text.StringBuilder sb, int depth)
        {
            string pad = new string('\t', depth);
            foreach (ConfigNode.Value v in node.values)
                sb.Append(pad).Append(v.name).Append(" = ").Append(v.value).Append('\n');
            foreach (ConfigNode child in node.nodes)
            {
                sb.Append(pad).Append(child.name).Append('\n').Append(pad).Append("{\n");
                WriteBody(child, sb, depth + 1);
                sb.Append(pad).Append("}\n");
            }
        }

        private static string Indent(string body)
        {
            return string.Join("\n", body.Split('\n').Select(l => l.Length == 0 ? l : "\t\t" + l));
        }

        // ------------------------------------------------------------ load decision

        [Theory]
        [InlineData(false, true, null, "A", "EnterFromTeleport")]
        [InlineData(true, true, "A", "A", "EnterFromTeleport")]
        [InlineData(true, false, null, "A", "StayOffAnnounce")]
        [InlineData(true, false, "B", "A", "StayOffAnnounce")]
        [InlineData(true, false, "A", "A", "StayOffQuiet")]
        [InlineData(false, false, null, "A", "NotOff")]
        [InlineData(false, false, "A", "A", "ReturnToTimeline")]
        [InlineData(false, false, "B", "A", "ClearOtherFolder")]
        public void DecideLoad_Table(bool marked, bool entry, string active, string current,
            string expectedName)
        {
            var expected = (OffTimelineLoadDecision)Enum.Parse(typeof(OffTimelineLoadDecision), expectedName);
            Assert.Equal(expected, OffTimelineMode.DecideLoad(marked, entry, active, current));
        }

        [Fact]
        public void ResolveColdReason_OffTimelineReturn_IsItsOwnReason()
        {
            Assert.Contains(LoadReconcilePolicy.ColdReasonOffTimelineReturn, LoadReconcilePolicy.ColdReasons);
            Assert.Equal("off-timeline-return", LoadReconcilePolicy.ColdReasonOffTimelineReturn);
            // The arm resets initialLoadDone and the previous folder, which would read main-menu.
            Assert.Equal(LoadReconcilePolicy.ColdReasonOffTimelineReturn,
                LoadReconcilePolicy.ResolveColdReason(EarlyLoadKind.Cold, false, 3, null, "A",
                    rewatchReturnArmed: false, offTimelineReturnArmed: true));
            Assert.Equal(LoadReconcilePolicy.ColdReasonMainMenu,
                LoadReconcilePolicy.ResolveColdReason(EarlyLoadKind.Cold, false, 3, null, "A"));
            // Not Cold: no reason, armed or not.
            Assert.Null(LoadReconcilePolicy.ResolveColdReason(EarlyLoadKind.InSession, true, 3, "A", "A",
                offTimelineReturnArmed: true));
        }

        // ------------------------------------------------------------ gate third reason

        [Fact]
        public void Gate_OffTimeline_IsInertInItsOwnFolderOnly()
        {
            ParsekGameModeGate.ModeOverrideForTesting = Game.Modes.CAREER;
            ParsekGameModeGate.SceneOverrideForTesting = GameScenes.FLIGHT;
            ParsekGameModeGate.SaveFolderOverrideForTesting = "career_a";
            Assert.False(ParsekGameModeGate.IsInertForCurrentGame);

            OffTimelineMode.Enter("career_a", null, 500.0, "test");
            Assert.True(ParsekGameModeGate.IsInertForCurrentGame);
            Assert.True(ParsekGameModeGate.IsOffTimelineForCurrentSave(out string folder));
            Assert.Equal("career_a", folder);
            Assert.True(ParsekGameModeGate.CheckInert("ParsekFlight.Start"));
            Assert.Contains(logLines, l => l.Contains("[GameModeGate]")
                && l.Contains("save 'career_a' is off the Parsek timeline")
                && l.Contains("site=ParsekFlight.Start")
                && l.Contains(OffTimelineMode.ReturnSaveName));
            Assert.Contains(logLines, l => l.Contains("[OffTimeline]") && l.Contains("Off the Parsek timeline: save='career_a'"));

            ParsekGameModeGate.SaveFolderOverrideForTesting = "career_b";
            Assert.False(ParsekGameModeGate.IsInertForCurrentGame);
            Assert.False(ParsekGameModeGate.CheckInert("ParsekFlight.Start"));

            ParsekGameModeGate.ResetForTesting();
            Assert.False(OffTimelineMode.IsAnyActive);
        }

        [Fact]
        public void Gate_OffTimeline_NeverMakesAMissionGameActive()
        {
            ParsekGameModeGate.ModeOverrideForTesting = Game.Modes.MISSION;
            ParsekGameModeGate.SaveFolderOverrideForTesting = "m";
            Assert.True(ParsekGameModeGate.IsInertForCurrentGame);
            Assert.False(ParsekGameModeGate.IsCurrentGameActiveMode);
            ParsekGameModeGate.ModeOverrideForTesting = Game.Modes.SANDBOX;
            Assert.True(ParsekGameModeGate.IsCurrentGameActiveMode);
        }

        [Fact]
        public void OffTimelineClear_LogsOnlyWhenSet()
        {
            OffTimelineMode.Clear("nothing set");
            Assert.DoesNotContain(logLines, l => l.Contains("Off-timeline state cleared"));
            OffTimelineMode.Enter("s", null, 1.0, "test");
            OffTimelineMode.Clear("main-menu");
            Assert.Contains(logLines, l => l.Contains("[OffTimeline]") && l.Contains("Off-timeline state cleared: save='s' reason=main-menu"));
            Assert.False(OffTimelineMode.IsAnyActive);
            OffTimelineMode.Enter("", null, 1.0, "test");
            Assert.False(OffTimelineMode.IsAnyActive);
            Assert.Contains(logLines, l => l.Contains("[OffTimeline]") && l.Contains("not set: no save folder"));
        }

        // ------------------------------------------------------------ inert OnSave guard

        [Theory]
        [InlineData(true, true, true, false, "CopyStash")]
        [InlineData(true, false, false, false, "CopyStash")]
        [InlineData(true, true, true, true, "CopyStash")]
        [InlineData(false, false, false, false, "NothingInertMode")]
        [InlineData(false, false, true, false, "NothingInertMode")]
        [InlineData(false, true, true, false, "MarkerOnly")]
        [InlineData(false, true, false, false, "NothingWarn")]
        // The mirror of the off-timeline latch: an instance that loaded on the timeline never
        // writes a marked node, whatever the live state reads.
        [InlineData(false, true, true, true, "NothingWarn")]
        public void DecideInertSaveWrite_Table(bool stash, bool active, bool off, bool loadedOn, string expectedName)
        {
            var expected = (ParsekScenario.InertSaveWrite)Enum.Parse(typeof(ParsekScenario.InertSaveWrite), expectedName);
            Assert.Equal(expected, ParsekScenario.DecideInertSaveWrite(stash, active, off, loadedOn));
        }

        // catches: OnSave deciding from the global off switch alone, so an instance that loaded
        // off the timeline runs the full on-timeline save once the main menu cleared the switch.
        [Theory]
        [InlineData(false, "NotLoaded", "Normal")]
        [InlineData(false, "OnTimeline", "Normal")]
        [InlineData(false, "OtherInert", "Normal")]
        [InlineData(false, "OffTimeline", "InertPassthrough")]
        [InlineData(true, "NotLoaded", "InertPassthrough")]
        [InlineData(true, "OnTimeline", "InertPassthrough")]
        [InlineData(true, "OtherInert", "InertPassthrough")]
        [InlineData(true, "OffTimeline", "InertPassthrough")]
        public void DecideOnSaveRoute_Table(bool gateInert, string atLoad, string expectedName)
        {
            var timeline = (ParsekScenario.TimelineAtLoad)Enum.Parse(typeof(ParsekScenario.TimelineAtLoad), atLoad);
            var expected = (ParsekScenario.OnSaveRoute)Enum.Parse(typeof(ParsekScenario.OnSaveRoute), expectedName);
            Assert.Equal(expected, ParsekScenario.DecideOnSaveRoute(gateInert, timeline));
        }

        [Fact]
        public void FormatOffSaveNotice_NamesTheReturnSaveOnlyWhileItExists()
        {
            Assert.Contains("Load 'Parsek - before teleport' or an older save",
                OffTimelineMode.FormatOffSaveNotice(null, true));
            string gone = OffTimelineMode.FormatOffSaveNotice("Parsek - before teleport", false);
            Assert.DoesNotContain("Parsek - before teleport", gone);
            Assert.Contains("Load any save from before the teleport to return to your timeline.", gone);
        }

        private static ConfigNode FreshSaveNode()
        {
            var saved = new ConfigNode("SCENARIO");
            saved.AddValue("name", "ParsekScenario");
            saved.AddValue("scene", "5, 7, 8");
            return saved;
        }

        [Fact]
        public void InertOnSave_NoStashOffTimeline_WritesTheMarkerOnlyAndWarns()
        {
            ParsekGameModeGate.ModeOverrideForTesting = Game.Modes.CAREER;
            ParsekGameModeGate.SaveFolderOverrideForTesting = "career_a";
            OffTimelineMode.Enter("career_a", OffTimelineMode.ReturnSaveName, 77.0, "test");
            var scenario = new ParsekScenario();
            ConfigNode saved = FreshSaveNode();

            scenario.WriteInertGameModeNode(saved);

            Assert.True(OffTimelineMode.IsMarked(saved));
            Assert.Equal("77", saved.GetValue(OffTimelineMode.SinceUtKey));
            Assert.Empty(saved.GetNodes(OffTimelineMode.HeldNodeName));
            Assert.Contains(logLines, l => l.Contains("[WARN]") && l.Contains("[Scenario]")
                && l.Contains("wrote the off-timeline marker only"));
        }

        [Fact]
        public void InertOnSave_NoStashActiveGameNotOff_WritesNothingAndWarns()
        {
            ParsekGameModeGate.ModeOverrideForTesting = Game.Modes.CAREER;
            ParsekGameModeGate.SaveFolderOverrideForTesting = "career_a";
            var scenario = new ParsekScenario();
            ConfigNode saved = FreshSaveNode();

            scenario.WriteInertGameModeNode(saved);

            Assert.Equal(2, saved.values.Count);
            Assert.Empty(saved.nodes.Cast<ConfigNode>());
            Assert.Contains(logLines, l => l.Contains("[WARN]") && l.Contains("[Scenario]")
                && l.Contains("wrote nothing (never an empty Parsek state)"));
        }

        [Fact]
        public void InertOnSave_NoStashMissionGame_WritesNothingWithoutAWarn()
        {
            ParsekGameModeGate.ModeOverrideForTesting = Game.Modes.MISSION;
            var scenario = new ParsekScenario();
            ConfigNode saved = FreshSaveNode();

            scenario.WriteInertGameModeNode(saved);

            Assert.Equal(2, saved.values.Count);
            Assert.DoesNotContain(logLines, l => l.Contains("[WARN]") && l.Contains("[Scenario]"));
            Assert.Contains(logLines, l => l.Contains("[Scenario]") && l.Contains("(0 entries)"));
        }

        [Fact]
        public void InertOnSave_OffTimelineStash_WritesTheMarkedNodeVerbatim()
        {
            ParsekGameModeGate.ModeOverrideForTesting = Game.Modes.CAREER;
            ParsekGameModeGate.SaveFolderOverrideForTesting = "career_a";
            var loaded = new ConfigNode("SCENARIO");
            loaded.AddNode("RECORDING_TREE").AddValue("id", "tree_x");
            ConfigNode marked = OffTimelineMode.BuildMarkedNode(loaded, null, 5.0);
            OffTimelineMode.Enter("career_a", null, 5.0, "test");
            var scenario = new ParsekScenario();
            scenario.StashInertGameModeNode(marked, OffTimelineMode.InertPassthroughReason);
            ConfigNode saved = FreshSaveNode();

            scenario.WriteInertGameModeNode(saved);

            Assert.True(OffTimelineMode.IsMarked(saved));
            Assert.Equal("tree_x", saved.GetNode(OffTimelineMode.HeldNodeName).GetNode("RECORDING_TREE").GetValue("id"));
            Assert.Contains(logLines, l => l.Contains("[Scenario]")
                && l.Contains("OnSave: off the Parsek timeline - wrote the loaded Parsek node back verbatim"));
        }

        // ------------------------------------------------------------ hook scope

        [Theory]
        [InlineData(true, false, false, true, "Intercept")]
        [InlineData(true, false, false, false, "PassThrough")]
        [InlineData(true, true, false, true, "PassThrough")]
        [InlineData(true, false, true, true, "PassThrough")]
        [InlineData(false, false, false, true, "PassThrough")]
        public void HookScope_Decide_Table(bool runOriginal, bool inert, bool bypass, bool inScope,
            string expectedName)
        {
            var expected = (CheatTeleportHookDecision)Enum.Parse(typeof(CheatTeleportHookDecision), expectedName);
            Assert.Equal(expected, CheatTeleportPlayerScope.Decide(runOriginal, inert, bypass, inScope));
        }

        [Fact]
        public void HookScope_OpenClose_NestsAndClears()
        {
            Assert.False(CheatTeleportPlayerScope.IsOpen);
            CheatTeleportPlayerScope.Open("Set Orbit button");
            CheatTeleportPlayerScope.Open("inner");
            CheatTeleportPlayerScope.Close();
            Assert.True(CheatTeleportPlayerScope.IsOpen);
            CheatTeleportPlayerScope.Close();
            Assert.False(CheatTeleportPlayerScope.IsOpen);
            Assert.Null(CheatTeleportPlayerScope.Source);
            CheatTeleportPlayerScope.Close(); // an unmatched close stays at zero
            Assert.False(CheatTeleportPlayerScope.IsOpen);
        }

        [Fact]
        public void HookScope_ShouldIntercept_ReadsTheGateAndLogsAPlayerCallThatStaysStock()
        {
            ParsekGameModeGate.ModeOverrideForTesting = Game.Modes.CAREER;
            ParsekGameModeGate.SaveFolderOverrideForTesting = "career_a";

            Assert.False(CheatTeleportPlayerScope.ShouldIntercept(true, "SetShipOrbit")); // direct caller
            CheatTeleportPlayerScope.Open("Set Orbit button");
            Assert.True(CheatTeleportPlayerScope.ShouldIntercept(true, "SetShipOrbit"));

            CheatTeleportPlayerScope.BeginReplay();
            Assert.False(CheatTeleportPlayerScope.ShouldIntercept(true, "SetShipOrbit"));
            CheatTeleportPlayerScope.EndReplay();
            Assert.Contains(logLines, l => l.Contains("[CheatTeleport]") && l.Contains("runs as stock: the replay"));

            // Already off the timeline: no dialog, the teleport just runs.
            OffTimelineMode.Enter("career_a", null, 1.0, "test");
            Assert.False(CheatTeleportPlayerScope.ShouldIntercept(true, "SetShipOrbit"));
            Assert.Contains(logLines, l => l.Contains("[CheatTeleport]")
                && l.Contains("from Set Orbit button runs as stock: Parsek is inert in this game"));
        }

        // ------------------------------------------------------------ entry intent and replay

        // A Game the test can hand out as the loaded-game token: never loaded, never read.
        // HighLogic.CurrentGame reads and writes HighLogic.fetch, which is null headless.
        private static Game CurrentGameToken()
        {
            if (HighLogic.fetch == null)
                HighLogic.fetch = BackgroundRecorderCharacterizationSupport.Alive<HighLogic>();
            Game token = (Game)System.Runtime.Serialization.FormatterServices.GetUninitializedObject(typeof(Game));
            HighLogic.CurrentGame = token;
            return token;
        }

        [Fact]
        public void EntryIntent_ConsumedByTheReturnSaveFlightLoad_OnceAndOnlyThen()
        {
            float now = 100f;
            CheatTeleportTestMode.RealtimeForTesting = () => now;
            HighLogic priorFetch = HighLogic.fetch;
            try
            {
                var teleport = CapturedTeleport.ForSetOrbit("Set Orbit button", 1, 0.1, 700000, 5, 10, 0.5, 20, 0);
                Game reload = CurrentGameToken();
                CheatTeleportTestMode.ArmEntryIntent("career_a", OffTimelineMode.ReturnSaveName, reload, teleport, 900.0);
                now = 112f;
                Assert.True(CheatTeleportTestMode.TryConsumeEntryIntent("career_a", GameScenes.FLIGHT,
                    out CapturedTeleport got, out double since, out _));
                Assert.Same(teleport, got);
                Assert.Equal(900.0, since);
                Assert.Contains(logLines, l => l.Contains("[INFO][CheatTeleport]")
                    && l.Contains("Teleport entry intent consumed by the entry reload: save='career_a' scene=FLIGHT")
                    && l.Contains("returnSaveLoad=True elapsed=12.00s"));
                // Once only.
                Assert.False(CheatTeleportTestMode.TryConsumeEntryIntent("career_a", GameScenes.FLIGHT, out _, out _, out _));
            }
            finally
            {
                if (HighLogic.fetch != null)
                    HighLogic.CurrentGame = null;
                HighLogic.fetch = priorFetch;
            }
        }

        // catches: an intent whose entry LoadScene never ran replaying the teleport on a later
        // FLIGHT load of that folder (another save, a quickload, a load minutes later).
        [Theory]
        [InlineData("scene", "NotFlight")]
        [InlineData("folder", "OtherSaveFolder")]
        [InlineData("game", "NotTheReturnSaveLoad")]
        public void EntryIntent_AnyOtherLoad_DropsItWithItsReason_AndTellsThePlayer(string what, string expected)
        {
            float now = 100f;
            CheatTeleportTestMode.RealtimeForTesting = () => now;
            HighLogic priorFetch = HighLogic.fetch;
            try
            {
                var teleport = CapturedTeleport.ForSetOrbit("Set Orbit button", 1, 0.1, 700000, 5, 10, 0.5, 20, 0);
                Game reload = CurrentGameToken();
                CheatTeleportTestMode.ArmEntryIntent("career_a", OffTimelineMode.ReturnSaveName, reload, teleport, 900.0);
                string folder = "career_a";
                GameScenes scene = GameScenes.FLIGHT;
                switch (what)
                {
                    case "scene": scene = GameScenes.SPACECENTER; break;
                    case "folder": folder = "career_b"; break;
                    case "game": CurrentGameToken(); break;
                }
                Assert.False(CheatTeleportTestMode.TryConsumeEntryIntent(folder, scene, out CapturedTeleport got, out _,
                    out string notice));
                Assert.Null(got);
                Assert.False(CheatTeleportTestMode.HasEntryIntent);
                Assert.Contains(logLines, l => l.Contains("[WARN][CheatTeleport]")
                    && l.Contains("Teleport entry intent dropped: reason=" + expected + " "));
                // The seam's CheatTeleport step reads the drop as an entry failure.
                Assert.Equal(CheatTeleportTestMode.OutcomeIntentDroppedPrefix + expected,
                    CheatTeleportTestMode.LastOutcome);
                // The teleport never runs now: the caller posts the entry-failure message.
                Assert.Equal(CheatTeleportTestMode.ReturnSaveNotLoadedMessage, notice);
            }
            finally
            {
                if (HighLogic.fetch != null)
                    HighLogic.CurrentGame = null;
                HighLogic.fetch = priorFetch;
            }
        }

        [Fact]
        public void EvaluateEntryIntent_Table()
        {
            Guid run = Guid.NewGuid();
            Func<Guid, string, GameScenes, bool, TeleportEntryIntentVerdict> eval =
                (process, folder, scene, returnLoad) => CheatTeleportTestMode.EvaluateEntryIntent(
                    run, "career_a", process, folder, scene, returnLoad);
            Assert.Equal(TeleportEntryIntentVerdict.Consume, eval(run, "career_a", GameScenes.FLIGHT, true));
            Assert.Equal(TeleportEntryIntentVerdict.StaleCrossRun, eval(Guid.NewGuid(), "career_a", GameScenes.FLIGHT, true));
            Assert.Equal(TeleportEntryIntentVerdict.OtherSaveFolder, eval(run, "career_b", GameScenes.FLIGHT, true));
            Assert.Equal(TeleportEntryIntentVerdict.OtherSaveFolder, eval(run, null, GameScenes.FLIGHT, true));
            Assert.Equal(TeleportEntryIntentVerdict.NotFlight, eval(run, "career_a", GameScenes.SPACECENTER, true));
            Assert.Equal(TeleportEntryIntentVerdict.NotTheReturnSaveLoad, eval(run, "career_a", GameScenes.FLIGHT, false));
            // The process check comes first: a cross-run intent never reads as anything else.
            Assert.Equal(TeleportEntryIntentVerdict.StaleCrossRun, eval(Guid.NewGuid(), "career_b", GameScenes.SPACECENTER, false));
        }

        // catches: a slow flight load (a large or modded save) dropping the teleport on a clock,
        // when the loaded-game identity already names the one load it belongs to.
        [Fact]
        public void EntryIntent_ASlowEntryReload_IsStillConsumed()
        {
            float now = 100f;
            CheatTeleportTestMode.RealtimeForTesting = () => now;
            HighLogic priorFetch = HighLogic.fetch;
            try
            {
                var teleport = CapturedTeleport.ForSetOrbit("Set Orbit button", 1, 0.1, 700000, 5, 10, 0.5, 20, 0);
                Game reload = CurrentGameToken();
                CheatTeleportTestMode.ArmEntryIntent("career_a", OffTimelineMode.ReturnSaveName, reload, teleport, 900.0);
                now = 100f + 600f;
                Assert.True(CheatTeleportTestMode.TryConsumeEntryIntent("career_a", GameScenes.FLIGHT,
                    out CapturedTeleport got, out _, out string notice));
                Assert.Same(teleport, got);
                Assert.Null(notice);
                Assert.DoesNotContain(logLines, l => l.Contains("Teleport entry intent dropped"));
            }
            finally
            {
                if (HighLogic.fetch != null)
                    HighLogic.CurrentGame = null;
                HighLogic.fetch = priorFetch;
            }
        }

        [Fact]
        public void PendingState_ClearedWithOneLine()
        {
            CheatTeleportTestMode.SetPendingReplay(CapturedTeleport.ForRendezvous("console /rendezvous",
                Guid.NewGuid(), "Station", new Vector3d(100, 0, 0), Vector3d.zero));
            Assert.True(CheatTeleportTestMode.HasPendingReplay);
            CheatTeleportTestMode.ClearPending("main-menu");
            Assert.False(CheatTeleportTestMode.HasPendingReplay);
            Assert.Contains(logLines, l => l.Contains("[CheatTeleport]") && l.Contains("pending state cleared: reason=main-menu"));
            logLines.Clear();
            CheatTeleportTestMode.ClearPending("again");
            Assert.Empty(logLines);
        }

        [Theory]
        [InlineData(true, true, true, true, false, 0.0, "Run")]
        [InlineData(true, true, true, true, true, 0.0, "Wait")]
        [InlineData(true, true, true, true, true, 10.0, "Run")]
        [InlineData(true, false, false, false, false, 5.0, "Wait")]
        [InlineData(false, false, false, false, false, 59.0, "Wait")]
        [InlineData(false, false, false, false, false, 60.0, "GiveUp")]
        [InlineData(true, true, false, true, false, 60.0, "GiveUp")]
        // catches: a replay before stock's PostInit captured the revert snapshot, so Revert to
        // Launch of a pad vessel lands in the teleported spot; the unpack fallback does not
        // bypass it either.
        [InlineData(true, true, true, false, false, 0.0, "Wait")]
        [InlineData(true, true, true, false, true, 30.0, "Wait")]
        [InlineData(true, true, true, false, false, 60.0, "GiveUp")]
        public void DecideReplayStep_Table(bool flight, bool ready, bool vessel, bool postInit, bool packed,
            double waited, string expectedName)
        {
            var expected = (TeleportReplayStep)Enum.Parse(typeof(TeleportReplayStep), expectedName);
            Assert.Equal(expected, CheatTeleportTestMode.DecideReplayStep(flight, ready, vessel, postInit, packed, waited));
        }

        [Fact]
        public void PostInitCaptured_OnlyANewSnapshotCounts()
        {
            object last = new object();
            Assert.False(CheatTeleportTestMode.IsPostInitCaptured(null, null));
            Assert.False(CheatTeleportTestMode.IsPostInitCaptured(null, last));
            Assert.False(CheatTeleportTestMode.IsPostInitCaptured(last, last));
            Assert.True(CheatTeleportTestMode.IsPostInitCaptured(new object(), last));
            Assert.True(CheatTeleportTestMode.IsPostInitCaptured(new object(), null));
        }

        [Fact]
        public void SetPendingReplay_RemembersTheLastFlightsSnapshotAndSaysWhatItWaitsFor()
        {
            object last = new object();
            CheatTeleportTestMode.PostInitStateForTesting = () => last;
            CheatTeleportTestMode.SetPendingReplay(CapturedTeleport.ForSetOrbit("Set Orbit button", 1, 0.1, 700000, 5, 10, 0.5, 20, 0));
            Assert.True(CheatTeleportTestMode.HasPendingReplay);
            Assert.Contains(logLines, l => l.Contains("[INFO][CheatTeleport]")
                && l.Contains("Teleport replay pending after the entry reload (waits for stock's revert snapshot, then the unpack): previousPostInit=True"));
        }

        [Fact]
        public void ReplayOutcome_NamesTheReturnSave()
        {
            Assert.Contains("'" + OffTimelineMode.ReturnSaveName + "'", CheatTeleportTestMode.FormatReplayOutcome(true, null));
            string failed = CheatTeleportTestMode.FormatReplayOutcome(false, "the target 'X' is not in this save");
            Assert.Contains("did not run (the target 'X' is not in this save)", failed);
            Assert.Contains("'" + OffTimelineMode.ReturnSaveName + "'", failed);
        }

        [Fact]
        public void CapturedTeleport_Describe_IsInvariant()
        {
            CultureInfo previous = Thread.CurrentThread.CurrentCulture;
            try
            {
                Thread.CurrentThread.CurrentCulture = new CultureInfo("de-DE");
                string orbit = CapturedTeleport.ForSetOrbit("Set Orbit button", 1, 0.25, 700000.5, 5, 10, 0.5, 20, 0)
                    .Describe();
                Assert.Contains("kind=SetOrbit", orbit);
                Assert.Contains("ecc=0.25", orbit);
                Assert.Contains("sma=700000.5", orbit);
                string pos = CapturedTeleport.ForSetPosition("Set Position button", 1, -0.5, 74.5, 1000,
                    UnityEngine.Vector3.zero, true, false, 0.1).Describe();
                Assert.Contains("lat=-0.5", pos);
                Assert.Contains("lon=74.5", pos);
            }
            finally
            {
                Thread.CurrentThread.CurrentCulture = previous;
            }
        }
    }
}
