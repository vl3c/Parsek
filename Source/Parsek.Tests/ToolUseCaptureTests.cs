using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using Parsek.Patches;
using UnityEngine;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>When a tool marks the flight being recorded (multiplayer R3E-08, pure half).</summary>
    public class ToolUseDecisionTests
    {
        [Theory]
        [InlineData(ToolKind.GravityHack)]
        [InlineData(ToolKind.CheatTeleport)]
        [InlineData(ToolKind.CheatCurrency)]
        [InlineData(ToolKind.CheatOption)]
        [InlineData(ToolKind.DebugAction)]
        [InlineData(ToolKind.TestTooling)]
        [InlineData(ToolKind.ContentDiffers)]
        public void EveryKind_IsRecordedOnlyArmedAndRecording(ToolKind kind)
        {
            Assert.True(ToolUseDecision.ShouldRecord(true, true, kind));
            Assert.False(ToolUseDecision.ShouldRecord(false, true, kind));
            Assert.False(ToolUseDecision.ShouldRecord(true, false, kind));
            Assert.False(ToolUseDecision.ShouldRecord(false, false, kind));
        }

        [Fact]
        public void ATimeJumpsMove_IsNoCheatTeleport()
        {
            Assert.False(ToolUseDecision.ShouldRecord(true, true, ToolKind.CheatTeleport, TeleportCause.TimeJump));
            Assert.True(ToolUseDecision.ShouldRecord(true, true, ToolKind.CheatTeleport, TeleportCause.CheatMenu));
        }

        [Theory]
        [InlineData((int)CheatTeleportAction.NoLiveRecording, false)]
        [InlineData((int)CheatTeleportAction.OtherVessel, false)]
        [InlineData((int)CheatTeleportAction.CrossBodyHandledBySoi, true)]
        [InlineData((int)CheatTeleportAction.OnRailsRecapture, true)]
        [InlineData((int)CheatTeleportAction.OnRailsToAbsolute, true)]
        [InlineData((int)CheatTeleportAction.OffRailsSameBody, true)]
        [InlineData((int)CheatTeleportAction.OffRailsCrossBody, true)]
        public void OnlyATeleportOfTheRecordedVessel_Counts(int action, bool expected)
        {
            Assert.Equal(expected, ToolUseDecision.TeleportMovedRecordedVessel((CheatTeleportAction)action));
        }

        [Fact]
        public void GravityDetail_NamesTheFirstChange_AndCountsTheRest()
        {
            Assert.Null(ToolUseDecision.GravityDetail(null));
            Assert.Null(ToolUseDecision.GravityDetail(new List<string>()));
            Assert.Equal("Mun x0.5", ToolUseDecision.GravityDetail(new List<string> { "Mun x0.5" }));
            Assert.Equal("Mun x0.5 +2 more",
                ToolUseDecision.GravityDetail(new List<string> { "Mun x0.5", "Minmus x2", "g0 x3" }));
        }
    }

    /// <summary>
    /// The sites that mark a race flight with the tools Parsek already detects (multiplayer
    /// R3E-08), what a cut does to the marks, and that a single-player save gets none.
    /// </summary>
    [Collection("Sequential")]
    public class ToolUseCaptureTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();
        private readonly FlightRecorder recorder = new FlightRecorder();
        private readonly Recording rec = new Recording { RecordingId = "live", TreeId = "t", VesselName = "Ship" };

        public ToolUseCaptureTests()
        {
            ParsekLog.ResetTestOverrides();
            RecordingStore.ResetForTesting();
            LedgerOrchestrator.ResetForTesting();
            ParsekGameModeGate.ResetForTesting();
            CheatTeleportTestMode.ResetForTesting();
            FactCapture.ArmForLoadedSave(false, "test");
            FactCapture.ResetForTesting();
            var tree = new RecordingTree { Id = "t", TreeName = "T", RootRecordingId = "live", ActiveRecordingId = "live" };
            tree.AddOrReplaceRecording(rec);
            recorder.ActiveTree = tree;
            recorder.IsRecording = true;
            PhysicsFramePatch.ActiveRecorder = recorder;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.VerboseOverrideForTesting = true;
        }

        public void Dispose()
        {
            PhysicsFramePatch.ActiveRecorder = null;
            FactCapture.ArmForLoadedSave(false, "test");
            FactCapture.ResetForTesting();
            RaceGate.Clear(out _);
            ParsekGameModeGate.ResetForTesting();
            CheatTeleportTestMode.ResetForTesting();
            LedgerOrchestrator.ResetForTesting();
            RecordingStore.ResetForTesting();
            ParsekLog.ResetTestOverrides();
        }

        private static ToolUse Use(ToolKind kind, string detail, double ut)
        {
            return new ToolUse { Kind = kind, Detail = detail, FirstUT = ut };
        }

        private void Arm()
        {
            FactCapture.ArmForLoadedSave(true, "race");
        }

        /// <summary>The "tool used" lines since the last call.</summary>
        private string[] UsedLines()
        {
            string[] lines = logLines.Where(l => l.Contains("[INFO][FactCapture] Tool used"))
                .Select(l => l.Substring(l.IndexOf("Tool used", StringComparison.Ordinal))).ToArray();
            logLines.Clear();
            return lines;
        }

        private static string Node(Recording r)
        {
            var node = new ConfigNode("RECORDING");
            RecordingTreeRecordCodec.SaveRecordingInto(node, r);
            return node.ToString();
        }

        // ------------------------------------------------------------------ the recorder's note

        [Fact]
        public void AUse_IsKeptOncePerKindAndDetail_AtItsFirstDate_AndLoggedOnce()
        {
            Arm();
            Assert.True(recorder.NoteToolUse(ToolKind.CheatCurrency, "funds", 120.5));
            Assert.False(recorder.NoteToolUse(ToolKind.CheatCurrency, "funds", 130));
            Assert.True(recorder.NoteToolUse(ToolKind.CheatCurrency, "science", 130));
            Assert.True(recorder.NoteToolUse(ToolKind.CheatTeleport, "", 140));
            Assert.Equal(new List<ToolUse>
            {
                Use(ToolKind.CheatCurrency, "funds", 120.5),
                Use(ToolKind.CheatCurrency, "science", 130),
                Use(ToolKind.CheatTeleport, null, 140),
            }, rec.ToolUses);
            Assert.Equal(new[]
            {
                "Tool used in this flight: kind=CheatCurrency detail=funds ut=120.5 rec=live",
                "Tool used in this flight: kind=CheatCurrency detail=science ut=130 rec=live",
                "Tool used in this flight: kind=CheatTeleport detail=none ut=140 rec=live",
            }, UsedLines());
        }

        [Fact]
        public void AnEarlierUseThanTheOneKept_MovesItBack()
        {
            // A load to before the first use leaves the kept date; the flight then uses it earlier.
            Arm();
            rec.ToolUses = new List<ToolUse> { Use(ToolKind.CheatCurrency, "funds", 500) };
            Assert.True(recorder.NoteToolUse(ToolKind.CheatCurrency, "funds", 200));
            Assert.Equal(new List<ToolUse> { Use(ToolKind.CheatCurrency, "funds", 200) }, rec.ToolUses);
        }

        [Fact]
        public void NotRecording_OrNoRecordingToHoldIt_OrNoDate_NotesNothing()
        {
            Arm();
            recorder.IsRecording = false;
            Assert.False(recorder.NoteToolUse(ToolKind.CheatCurrency, "funds", 100));
            recorder.IsRecording = true;
            Assert.False(recorder.NoteToolUse(ToolKind.CheatCurrency, "funds", double.NaN));
            Assert.False(recorder.NoteToolUse(ToolKind.CheatCurrency, "funds", double.PositiveInfinity));
            Assert.Contains(logLines, l => l.Contains("[WARN][FactCapture] Tool use not noted, its date"));
            recorder.ActiveTree.ActiveRecordingId = "gone";
            Assert.False(recorder.NoteToolUse(ToolKind.CheatCurrency, "funds", 100));
            Assert.Contains(logLines, l => l.Contains("[WARN][FactCapture] Tool use not noted, no active recording")
                && l.Contains("rec=gone"));
            recorder.ActiveTree = null;
            Assert.False(recorder.NoteToolUse(ToolKind.CheatCurrency, "funds", 100));
            PhysicsFramePatch.ActiveRecorder = null;
            Assert.False(FlightRecorder.NoteToolUseOnActiveRecording(ToolKind.CheatCurrency, "funds", 100));
            Assert.Null(rec.ToolUses);
        }

        // ------------------------------------------------------------------ single player

        [Fact]
        public void OutsideARaceSave_EverySiteLeavesTheRecordingAndItsNodeAsTheyWere()
        {
            string before = Node(rec);
            FactCapture.NoteCommandSeamArmed();
            FactCapture.NoteTestBatchStarted(FactCapture.TestRunnerTool, () => true);
            recorder.NoteToolsOnAtStart("Mun x0.5", 100);
            recorder.NoteToolUse(ToolKind.CheatTeleport, null, 110);
            FlightRecorder.NoteToolUseOnActiveRecording(ToolKind.TestTooling, FactCapture.TestRunnerTool, 115);
            FactCapture.NoteContentDiffers(true, true, true, true, new[] { "rtg" });
            FactCapture.NoteSaveMark(FactCapture.ResearchUnderOtherTree, "start", 116);
            recorder.NoteToolsOnAtStart(null, 117);
            recorder.NoteChangedParts(null, 118);
            Assert.True(LiveOnlyIncome.CaptureCheatChange(StockPool.Funds, 5000, 120));

            Assert.Null(rec.ToolUses);
            Assert.Equal(before, Node(rec));
            Assert.False(FactCapture.TestToolingUsed);
            Assert.Empty(FactCapture.SaveMarks());
            Assert.DoesNotContain(logLines, l => l.Contains("[FactCapture]"));

            // The same calls in a race save: the sites above are live ones.
            Arm();
            recorder.NoteToolsOnAtStart("Mun x0.5", 100);
            Assert.Equal(3, rec.ToolUses.Count);
            Assert.Contains("TOOL_USE", Node(rec));
        }

        // ------------------------------------------------------------------ the test tools

        [Fact]
        public void ARecordingStartedWithTheSeamArmed_CarriesTheMarkFromItsStart()
        {
            FactCapture.NoteCommandSeamArmed();
            Arm();
            recorder.NoteToolsOnAtStart(null, 100);
            Assert.Equal(new List<ToolUse> { Use(ToolKind.TestTooling, "command-seam", 100) }, rec.ToolUses);
        }

        [Fact]
        public void ARecordingRunningWhenABatchStarts_CarriesTheMarkFromThatDate()
        {
            Arm();
            recorder.NoteToolsOnAtStart(null, 100);
            Assert.Null(rec.ToolUses);
            FactCapture.NoteTestBatchStarted(FactCapture.AutorunTool, () => true);
            FlightRecorder.NoteToolUseOnActiveRecording(ToolKind.TestTooling, FactCapture.AutorunTool, 160);
            Assert.Equal(new List<ToolUse> { Use(ToolKind.TestTooling, "autorun", 160) }, rec.ToolUses);
        }

        [Fact]
        public void AFlightWithNoToolRunning_CarriesNothing_ThoughOneRanInThisSave()
        {
            Arm();
            bool running = true;
            FactCapture.NoteTestBatchStarted(FactCapture.TestRunnerTool, () => running);
            running = false;
            Assert.True(FactCapture.TestToolingUsed);
            recorder.NoteToolsOnAtStart(null, 100);
            Assert.Null(rec.ToolUses);
        }

        [Fact]
        public void ARecordingStartedDuringABatchUnderTheSeam_CarriesBothTools()
        {
            FactCapture.NoteCommandSeamArmed();
            FactCapture.NoteTestBatchStarted(FactCapture.TestRunnerTool, () => true);
            Arm();
            recorder.NoteToolsOnAtStart(null, 100);
            Assert.Equal(new List<ToolUse>
            {
                Use(ToolKind.TestTooling, "command-seam", 100),
                Use(ToolKind.TestTooling, "in-game-tests", 100),
            }, rec.ToolUses);
        }

        // ------------------------------------------------------------------ an install that is not the race's

        [Fact]
        public void ARecordingStartedInAnotherInstall_SaysWhatDiffers_FromItsStart()
        {
            Arm();
            FactCapture.NoteContentDiffers(true, false, false, false, new[] { "rtg" });
            recorder.NoteToolsOnAtStart(null, 100);
            Assert.Equal(new List<ToolUse> { Use(ToolKind.ContentDiffers, "tree", 100) }, rec.ToolUses);
            rec.ToolUses = null;
            FactCapture.NoteContentDiffers(false, true, true, true, null);
            recorder.NoteToolsOnAtStart(null, 100);
            Assert.Equal(new List<ToolUse> { Use(ToolKind.ContentDiffers, "mods", 100), Use(ToolKind.ContentDiffers, "physics", 100),
                    Use(ToolKind.ContentDiffers, "planets", 100) },
                rec.ToolUses.OrderBy(u => u.Detail, StringComparer.Ordinal));
        }

        private static List<KeyValuePair<string, string>> Parts(params string[] nameAndVariant)
        {
            return nameAndVariant.Select(p => new KeyValuePair<string, string>(p?.Split('|')[0], p != null && p.Contains("|") ? p.Split('|')[1] : null)).ToList();
        }

        [Fact]
        public void AChangedPart_IsOneByItsNameOrByTheVariantItHas_AndIsNamedOnce()
        {
            // The key as the race's check writes it, which the recorder may not name.
            var changed = new HashSet<string> { "rtg", "large.tank", RaceContentDiff.VariantKey("adapter", "Solid") };
            Assert.Equal(new[] { "part:adapter", "part:large.tank", "part:rtg" }, ToolUseDecision.ChangedPartDetails(
                Parts("rtg", "rtg|White", "adapter|White", "adapter|Solid", "large_tank", "probeCore", null), changed));
            Assert.Empty(ToolUseDecision.ChangedPartDetails(Parts("adapter|White", "adapter", "probeCore|Solid"), changed));
        }

        [Fact]
        public void WithNoChangedPart_NoVesselIsLookedAt()
        {
            Arm();
            FactCapture.NoteContentDiffers(true, true, true, true, new string[0]);
            recorder.NoteChangedParts(null, 100);
            FlightRecorder.NoteChangedPartsOfMember(recorder.ActiveTree, null, 100);
            Assert.Null(rec.ToolUses);
        }

        /// <summary>
        /// At the start, at every change of the recorded vessel (the one listener the recorder has already), and
        /// for the ship a kerbal builds on, whose changes the recorder is not told of.
        /// </summary>
        [Fact]
        public void TheSitesThatLookAtTheParts()
        {
            string start = Collapse(Source("Recording/FlightRecorder.StartRecording.cs"));
            Assert.Contains("NoteToolsOnAtStart(gravityDetail, Planetarium.GetUniversalTime()); "
                + "NoteChangedParts(v, Planetarium.GetUniversalTime());", start);
            string modified = Collapse(Source("Recording/FlightRecorder.PartEvents.cs"));
            Assert.Contains("if (v.persistentId != RecordingVesselId) return; NoteChangedParts(v, Planetarium.GetUniversalTime());", modified);
            Assert.Contains("GameEvents.onVesselWasModified.Add(OnVesselWasModified);", Source("Controllers/ParsekFlight.cs"));
            string attached = Collapse(Source("Controllers/ParsekFlightSurfaceCapture.cs"));
            Assert.Contains("RecordForeignConstructionChange(vessel, part, attached: true); "
                + "FlightRecorder.NoteChangedPartsOfMember(host.activeTree, vessel, Planetarium.GetUniversalTime());", attached);
        }

        // ------------------------------------------------------------------ gravity, money, teleport

        [Fact]
        public void ChangedGravityAtTheStart_MarksTheFlight()
        {
            Arm();
            GravityHackDetector.BodyGravityReaderForTesting = () => new GravityHackDetector.GravityReading
            {
                Bodies = new List<GravityHackDetector.BodyGravity>
                {
                    new GravityHackDetector.BodyGravity("Kerbin", 1.0, 1.0),
                    new GravityHackDetector.BodyGravity("Mun", 0.083, 0.166),
                    new GravityHackDetector.BodyGravity("Minmus", 0.1, 0.05),
                },
            };
            try
            {
                Assert.Equal(2, GravityHackDetector.CheckBodyGravity("recording-start", out string detail));
                recorder.NoteToolsOnAtStart(detail, 100);
            }
            finally
            {
                GravityHackDetector.ResetForTesting();
            }
            Assert.Equal(new List<ToolUse> { Use(ToolKind.GravityHack, "Mun x0.5 +1 more", 100) }, rec.ToolUses);
        }

        [Fact]
        public void StockGravity_HasNoDetail()
        {
            GravityHackDetector.BodyGravityReaderForTesting = () => new GravityHackDetector.GravityReading
            {
                Bodies = new List<GravityHackDetector.BodyGravity>
                {
                    new GravityHackDetector.BodyGravity("Kerbin", 1.0, 1.0),
                },
            };
            try
            {
                Assert.Equal(0, GravityHackDetector.CheckBodyGravity("recording-start", out string detail));
                Assert.Null(detail);
            }
            finally
            {
                GravityHackDetector.ResetForTesting();
            }
        }

        [Theory]
        [InlineData(StockPool.Funds, "funds")]
        [InlineData(StockPool.Science, "science")]
        [InlineData(StockPool.Reputation, "reputation")]
        public void ACheatCurrencyChange_MarksTheFlightBeingRecorded(StockPool pool, string detail)
        {
            Arm();
            Assert.True(LiveOnlyIncome.CaptureCheatChange(pool, -20, 150));
            Assert.Equal(new List<ToolUse> { Use(ToolKind.CheatCurrency, detail, 150) }, rec.ToolUses);
            Assert.Equal(new[] { "Tool used in this flight: kind=CheatCurrency detail=" + detail + " ut=150 rec=live" },
                UsedLines());
        }

        [Fact]
        public void ACurrencyChangeTooSmallToFile_MarksNothing()
        {
            Arm();
            Assert.False(LiveOnlyIncome.CaptureCheatChange(StockPool.Funds, 0.0001, 150));
            Assert.Null(rec.ToolUses);
        }

        [Fact]
        public void TheRecordersCheatRow_StaysOnTheTimelineAfterARewind_AndSoDoesTheMark()
        {
            // Owner ruling: a cheat belongs to its moment. The row and the recording that carries the
            // mark both stay through a rewind to before it.
            Arm();
            LiveOnlyIncome.CaptureCheatChange(StockPool.Funds, 5000, 150);
            Assert.Equal(0, LiveOnlyIncome.DropAfterTimeTravelLoad(LoadKind.PlainRewind, 100));
            Assert.Contains(Ledger.Actions, a => LiveOnlyIncome.IsCheatRow(a) && a.UT == 150);
            Assert.Equal(new List<ToolUse> { Use(ToolKind.CheatCurrency, "funds", 150) }, rec.ToolUses);
        }

        [Fact]
        public void ATeleport_MarksTheFlight_AndATimeJumpDoesNot()
        {
            Arm();
            recorder.NoteToolUse(ToolKind.CheatTeleport, null, 150, TeleportCause.TimeJump);
            Assert.Null(rec.ToolUses);
            recorder.NoteToolUse(ToolKind.CheatTeleport, null, 160, TeleportCause.CheatMenu);
            Assert.Equal(new List<ToolUse> { Use(ToolKind.CheatTeleport, null, 160) }, rec.ToolUses);
        }

        // ------------------------------------------------------------------ teleport test mode

        [Fact]
        public void ATeleportIntoTheTestMode_LeavesNoMark_CancelledOrConfirmed()
        {
            Arm();
            CapturedTeleport teleport = CapturedTeleport.ForSetPosition("test", 1, 0, 0, 0, Vector3.zero, true, true, 1);
            // The click itself, refused here because a test host has no dialog to show.
            CheatTeleportTestMode.OnPlayerTeleportIntercepted(teleport, new TeleportEntryFacts());
            Assert.Null(rec.ToolUses);
            CheatTeleportTestMode.ConfirmTeleport(teleport);
            Assert.True(CheatTeleportTestMode.HasPendingConfirm);
            Assert.Null(rec.ToolUses);

            // The replay: Parsek is off, so the race host disarms the facts and the patch on stock's
            // teleport returns before it looks for a recorder.
            ParsekGameModeGate.ModeOverrideForTesting = Game.Modes.CAREER;
            ParsekGameModeGate.SceneOverrideForTesting = GameScenes.FLIGHT;
            ParsekGameModeGate.SaveFolderOverrideForTesting = "race_a";
            OffTimelineMode.Enter("race_a", null, 500.0, "test");
            Assert.True(ParsekGameModeGate.IsInertForCurrentGame);
            ParsekRaceBoot.ApplyAfterLoad(ParsekRaceBoot.DecideFor(new ParsekRaceBoot.GameFacts
            {
                HasGame = true, RaceNode = RaceLinkCodecTests.BuildLinkNode(), ActiveGameMode = true,
                ParsekInert = ParsekGameModeGate.IsInertForCurrentGame, SaveFolder = "race_a",
            }), "FLIGHT");
            ParsekRaceBoot.ReconcileSession(false);
            Assert.False(FactCapture.Armed);
            typeof(CheatTeleportPatch).GetMethod("Postfix", BindingFlags.Static | BindingFlags.NonPublic)
                .Invoke(null, new object[] { null });
            Assert.False(recorder.NoteToolUse(ToolKind.CheatTeleport, null, 510));
            Assert.Null(rec.ToolUses);
            Assert.Empty(UsedLines());
        }

        [Fact]
        public void NothingOfTheTestMode_NamesTheMark()
        {
            foreach (string file in new[]
            {
                "Controllers/CheatTeleportTestMode.cs", "Controllers/ParsekScenario.OffTimeline.cs",
            })
            {
                string text = Source(file);
                Assert.DoesNotContain("NoteToolUse", text);
                Assert.DoesNotContain("FactCapture", text);
            }
        }

        // ------------------------------------------------------------------ the sites in the source

        [Fact]
        public void TheSitesThatNeedAGame_CallTheNote()
        {
            string start = Source("Recording/FlightRecorder.StartRecording.cs");
            int flags = start.IndexOf("InitializeRecordingFlags(v);", StringComparison.Ordinal);
            int note = start.IndexOf(
                "NoteToolsOnAtStart(gravityDetail, Planetarium.GetUniversalTime());", StringComparison.Ordinal);
            // After the flags, which set IsRecording, and after the quickload trim, which would cut it.
            Assert.True(flags >= 0 && note > flags);
            Assert.True(note > start.IndexOf("PrepareQuickloadResumeStateIfNeeded();", StringComparison.Ordinal));

            string teleport = Collapse(Source("Recording/FlightRecorder.CheatTeleport.cs"));
            Assert.Contains("if (ToolUseDecision.TeleportMovedRecordedVessel(action)) "
                + "NoteToolUse(ToolKind.CheatTeleport, null, ut, cause);", teleport);
            // Before the outcome the SOI path handled leaves the method.
            Assert.True(teleport.IndexOf("NoteToolUse(ToolKind.CheatTeleport", StringComparison.Ordinal)
                < teleport.IndexOf("|| action == CheatTeleportAction.CrossBodyHandledBySoi) return action;",
                    StringComparison.Ordinal));

            string runner = Collapse(Source("InGameTests/InGameTestRunner.cs"));
            Assert.Single(Regex.Matches(runner, @"StartCoroutine\(RunBatch\(").Cast<Match>()
                .Select(m => "RunBatch").Distinct());
            Assert.Matches(@"IEnumerator RunBatch\(List<InGameTestInfo> tests\) \{ isRunning = true; .{0,300}?NoteTestToolingUse\(\);",
                runner);
            string addon = Collapse(Source("TestCommands/ParsekTestCommandAddon.cs"));
            Assert.Matches(@"if \(armed\) \{ ParsekLog\.Info\(Tag, [^;]*; FactCapture\.NoteCommandSeamArmed\(\);", addon);
        }

        private static string Source(string rel)
        {
            string root = Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,
                "..", "..", "..", "..", "..", "Source", "Parsek"));
            return SourceScanText.StripCSharpComments(
                SourceTextCache.ReadAllText(Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar))));
        }

        private static string Collapse(string text)
        {
            return Regex.Replace(text, @"\s+", " ");
        }

        // ------------------------------------------------------------------ cuts and carries

        private static List<ToolUse> ThreeUses()
        {
            return new List<ToolUse>
            {
                Use(ToolKind.TestTooling, "command-seam", 100),
                Use(ToolKind.CheatCurrency, "funds", 200),
                Use(ToolKind.CheatTeleport, null, 250),
            };
        }

        private static TrajectoryPoint PointAt(double ut)
        {
            return new TrajectoryPoint
            {
                ut = ut, altitude = 50000.0, bodyName = "Kerbin", rotation = Quaternion.identity, velocity = Vector3.zero,
            };
        }

        [Fact]
        public void AQuickloadTrim_KeepsAUseUpToTheCut_AndDropsALaterOne()
        {
            rec.Points.Add(PointAt(100));
            rec.Points.Add(PointAt(300));
            rec.ToolUses = ThreeUses();
            Assert.True(ParsekScenario.TrimRecordingPastUT(rec, 200));
            Assert.Equal(ThreeUses().Take(2).ToList(), rec.ToolUses);
            Assert.Contains(logLines, l => l.Contains("[VERBOSE][Recorder] ToolUse trimmed: rec=live"
                + " site=quickload-trim cutoffUT=200 dropped=1 kept=2"));
        }

        [Fact]
        public void AQuickloadTrimBeforeEveryUse_LeavesNoList_AndCountsAsAChange()
        {
            rec.ExplicitStartUT = 50;
            rec.ExplicitEndUT = 90;
            rec.ToolUses = ThreeUses();
            Assert.True(ParsekScenario.TrimRecordingPastUT(rec, 95));
            Assert.Null(rec.ToolUses);
            Assert.False(ParsekScenario.TrimRecordingPastUT(rec, 95));
        }

        [Fact]
        public void TheTailTrim_KeepsAUseBeforeTheNewEnd_AndDropsALaterOne()
        {
            Recording landed = LandedWithABoringTail();
            landed.ToolUses = new List<ToolUse>
            {
                Use(ToolKind.CheatCurrency, "funds", 102),
                Use(ToolKind.CheatCurrency, "science", 290),
            };
            Assert.True(RecordingOptimizer.TrimBoringTail(landed, new List<Recording> { landed }));
            Assert.True(landed.EndUT > 102 && landed.EndUT < 290);
            Assert.Equal(new List<ToolUse> { Use(ToolKind.CheatCurrency, "funds", 102) }, landed.ToolUses);
            Assert.Contains(logLines, l => l.Contains("ToolUse trimmed: rec=landed site=tail-trim")
                && l.Contains("dropped=1 kept=1"));
        }

        private static Recording LandedWithABoringTail()
        {
            var landed = new Recording
            {
                RecordingId = "landed", VesselName = "Lander", VesselSnapshot = new ConfigNode("VESSEL"),
                TerminalStateValue = TerminalState.Landed, ExplicitEndUT = 300.0,
                TerminalPosition = new SurfacePosition
                {
                    body = "Mun", latitude = 1, longitude = 2, altitude = 600,
                    rotation = Quaternion.identity, situation = SurfaceSituation.Landed,
                },
            };
            var frames = new List<TrajectoryPoint>();
            for (double t = 100; t <= 300; t += 5)
                frames.Add(new TrajectoryPoint
                {
                    ut = t, bodyName = "Mun", latitude = 1, longitude = 2, altitude = 600, rotation = Quaternion.identity,
                });
            landed.Points.AddRange(frames);
            landed.TrackSections.Add(new TrackSection
            {
                environment = SegmentEnvironment.SurfaceStationary, referenceFrame = ReferenceFrame.Absolute,
                startUT = 100, endUT = 300, frames = frames,
            });
            landed.PartEvents.Add(new PartEvent
            {
                ut = 125, partPersistentId = 100000u, partName = "landingLeg",
                eventType = PartEventType.DeployableExtended,
            });
            return landed;
        }

        [Fact]
        public void AReFlysSplit_GivesTheHeadAndTheTipTheirOwnUses()
        {
            Recording origin = rec;
            origin.RecordingId = "origin";
            origin.MergeState = MergeState.Immutable;
            var frames = new List<TrajectoryPoint> { PointAt(100), PointAt(200), PointAt(300) };
            origin.Points.AddRange(frames);
            origin.TrackSections.Add(new TrackSection
            {
                environment = SegmentEnvironment.Atmospheric, referenceFrame = ReferenceFrame.Absolute,
                startUT = 100, endUT = 300, sampleRateHz = 1f, minAltitude = float.NaN, maxAltitude = float.NaN,
                frames = frames,
            });
            origin.ToolUses = ThreeUses();
            var tree = new RecordingTree { Id = "t", TreeName = "T", RootRecordingId = "origin", ActiveRecordingId = "origin" };
            tree.AddOrReplaceRecording(origin);
            RecordingStore.AddCommittedInternal(origin);
            RecordingStore.AddCommittedTreeForTesting(tree);

            RecordingTreeSplitter.SplitOriginAtRewindUT(new ReFlySessionMarker
            {
                SessionId = "sess", TreeId = "t", ActiveReFlyRecordingId = "fork", OriginChildRecordingId = "origin",
                SupersedeTargetId = "origin", RewindPointUT = 200, InvokedUT = 200,
            }, null);

            Assert.Equal(ThreeUses().Take(1).ToList(), origin.ToolUses);
            Recording tip = tree.Recordings.Values.Single(r => r.RecordingId != "origin");
            Assert.Equal(ThreeUses().Skip(1).ToList(), tip.ToolUses);
        }

        [Fact]
        public void AHydrationRepair_AddsTheLoadedMarksToTheCommittedOnes()
        {
            Recording Copy(bool failed)
            {
                var r = new Recording { RecordingId = "root", TreeId = "tr", VesselName = "Root" };
                if (!failed)
                {
                    r.Points.Add(PointAt(100));
                    r.Points.Add(PointAt(300));
                }
                r.SidecarLoadFailed = failed;
                r.SidecarLoadFailureReason = failed ? "stale-sidecar-epoch" : null;
                return r;
            }
            RecordingTree Tree(Recording r)
            {
                var tree = new RecordingTree { Id = "tr", TreeName = "Tr", RootRecordingId = "root", ActiveRecordingId = "root" };
                tree.AddOrReplaceRecording(r);
                return tree;
            }
            Recording committed = Copy(false);
            committed.ToolUses = new List<ToolUse> { Use(ToolKind.CheatCurrency, "funds", 150) };
            RecordingStore.AddCommittedTreeForTesting(Tree(committed));
            RecordingStore.AddCommittedInternal(committed);
            Recording loaded = Copy(true);
            loaded.ToolUses = new List<ToolUse>
            {
                Use(ToolKind.CheatCurrency, "funds", 150), Use(ToolKind.TestTooling, "autorun", 260),
            };

            Assert.Equal(1, ParsekScenario.RestoreHydrationFailedRecordingsFromCommittedTree(Tree(loaded)));

            Assert.Equal(new List<ToolUse>
            {
                Use(ToolKind.CheatCurrency, "funds", 150), Use(ToolKind.TestTooling, "autorun", 260),
            }, loaded.ToolUses);
            Assert.Single(committed.ToolUses);
        }
    }
}
