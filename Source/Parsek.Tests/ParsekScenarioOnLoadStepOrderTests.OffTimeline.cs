using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using HarmonyLib;
using Parsek.Patches;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The teleport test mode's load step (design-teleport-test-mode.md 4, 5) through the real
    /// <c>ParsekScenario.OnLoad</c>, headless: the return to the timeline is a full Cold load
    /// with its own cold reason; the entry reload and a marked save go inert and keep the
    /// marked node for the save; a marked save says so once per load event.
    /// </summary>
    public partial class ParsekScenarioOnLoadStepOrderTests
    {
        private const string NoticeSeamRow = "seam ParsekHarmony.QueueNoticeForSettledScene";

        [Fact]
        public void FormatOffTimelineReturnCheck_ComparesAllThreeCounts()
        {
            Assert.Equal("Off-timeline return timeline check: committedRecordings before=3 after=3"
                + " committedTrees before=1 after=1 ledgerActions before=4 after=4 equal=true",
                ParsekScenario.FormatOffTimelineReturnCheck(3, 1, 4, 3, 1, 4, out bool? same));
            Assert.True(same);
            ParsekScenario.FormatOffTimelineReturnCheck(3, 1, 4, 3, 1, 5, out same);
            Assert.False(same);
            ParsekScenario.FormatOffTimelineReturnCheck(3, 1, 4, 2, 1, 4, out same);
            Assert.False(same);
            ParsekScenario.FormatOffTimelineReturnCheck(3, 2, 4, 3, 1, 4, out same);
            Assert.False(same);
            Assert.EndsWith(" equal=unknown",
                ParsekScenario.FormatOffTimelineReturnCheck(-1, -1, -1, 3, 1, 4, out same));
            Assert.Null(same);
        }

        // catches: a return load that stays inert, keeps the off state, classifies in-session
        // (memory's timeline as it stood at the teleport) or misses its cold reason.
        [Fact]
        public void TheReturnLoad_OfAnUnmarkedNodeInTheOffFolder_IsAFullColdLoadAndLeavesTheMode()
        {
            using (var fixture = new OffTimelineFixture(this))
            {
                bool offAfter = true;
                bool initialLoadDoneBefore = false;
                var scenario = new Scenario
                {
                    Kind = "Cold", Scene = GameScenes.SPACECENTER, LastOnSaveScene = GameScenes.FLIGHT,
                    PrimeWithColdLoad = true,
                    Arm = () =>
                    {
                        OffTimelineMode.Enter(fixture.SaveFolder, OffTimelineMode.ReturnSaveName, 500.0, "test");
                        // Counts no empty save reaches, so the check's line shows it compared
                        // the loaded timeline with them after the load.
                        StaticField("offTimelineEntryRecordings").SetValue(null, 999);
                        StaticField("offTimelineEntryTrees").SetValue(null, 998);
                        StaticField("offTimelineEntryLedgerActions").SetValue(null, 997);
                        StaticField("initialLoadDone").SetValue(null, true);
                        initialLoadDoneBefore = (bool)StaticField("initialLoadDone").GetValue(null);
                    },
                    AfterLoad = () => offAfter = OffTimelineMode.IsAnyActive,
                    SaveNode = () => UnmarkedSaveNode(),
                };

                List<string> rows = RunScenario(scenario);

                Assert.True(initialLoadDoneBefore);
                Assert.Equal("classified early=Cold refined=Cold", rows[0]);
                string classified = logLines.Single(l => l.Contains("Load classified:"));
                Assert.Contains(" coldReason=" + LoadReconcilePolicy.ColdReasonOffTimelineReturn + " ", classified);
                // A full load: the Cold branch ran to the end, nothing went inert.
                Assert.Contains("phase cold-start", rows);
                Assert.Contains("phase ledger-load", rows);
                Assert.Equal("timing phase=vessel-names-apply status=completed", rows.Last());
                Assert.DoesNotContain(logLines, l => l.Contains("Parsek node kept verbatim for save pass-through"));
                Assert.DoesNotContain(rows, r => r.StartsWith("threw ", StringComparison.Ordinal));
                Assert.False(offAfter);
                Assert.Contains(logLines, l => l.Contains("[INFO][OffTimeline]")
                    && l.Contains("Off-timeline state cleared: save='" + fixture.SaveFolder + "'"));
                Assert.Contains(logLines, l => l.Contains("[INFO][Scenario]")
                    && l.Contains("Off-timeline cold return armed"));
                Assert.Equal(new[] { "ParsekScenario.OnLoad(off-timeline-return)" }, fixture.GravityRestores);
                Assert.DoesNotContain(NoticeSeamRow, rows);
                // The return compares what it loaded with the timeline the teleport left, once.
                string check = logLines.Single(l => l.Contains("Off-timeline return timeline check:"));
                Assert.Contains("[WARN][OffTimeline]", check);
                Assert.Contains("committedRecordings before=999 after=0 committedTrees before=998 after=0"
                    + " ledgerActions before=997 after=", check);
                Assert.Contains(" equal=false loadStatus=completed", check);
                Assert.Equal(-1, (int)StaticField("offTimelineEntryRecordings").GetValue(null));
                Assert.False((bool)StaticField("offTimelineReturnCheckPending").GetValue(null));
            }
        }

        // catches: an entry reload that loads the timeline (Parsek running in the test world),
        // stashes the flat node (an older build would read it as the timeline) or loses the replay.
        [Fact]
        public void TheEntryReload_GoesInert_KeepsTheLoadedNodeHeldUnderTheMarker_AndPendsTheReplay()
        {
            using (var fixture = new OffTimelineFixture(this))
            {
                ConfigNode loaded = UnmarkedSaveNode();
                ConfigNode written = null;
                bool replayPending = false;
                var teleport = CapturedTeleport.ForSetOrbit("Set Orbit button", 1, 0.1, 700000, 5, 10, 0.5, 20, 0);
                var scenario = new Scenario
                {
                    Kind = "Entry", Scene = GameScenes.FLIGHT, LastOnSaveScene = GameScenes.FLIGHT,
                    PrimeWithColdLoad = false,
                    Arm = () =>
                    {
                        // The entry's LoadGame result is the game the reload's OnLoad runs under.
                        Game reload = (Game)FormatterServices.GetUninitializedObject(typeof(Game));
                        HighLogic.CurrentGame = reload;
                        CheatTeleportTestMode.ArmEntryIntent(fixture.SaveFolder, OffTimelineMode.ReturnSaveName,
                            reload, teleport, 777.25);
                    },
                    AfterLoad = () =>
                    {
                        replayPending = CheatTeleportTestMode.HasPendingReplay;
                        written = fixture.SaveNow();
                    },
                    SaveNode = () => loaded.CreateCopy(),
                };

                List<string> rows = RunScenario(scenario);

                Assert.Equal("classified <none>", rows[0]);
                Assert.Contains("call ParsekScenario.StashInertGameModeNode", rows);
                Assert.DoesNotContain("phase load-classify", rows);
                Assert.Contains(logLines, l => l.Contains("[INFO][Scenario]")
                    && l.Contains("OnLoad: " + OffTimelineMode.InertPassthroughReason
                        + " - Parsek node kept verbatim for save pass-through"));
                Assert.Contains(logLines, l => l.Contains("[INFO][CheatTeleport]")
                    && l.Contains("Teleport entry intent consumed by the entry reload: save='" + fixture.SaveFolder + "'"));
                Assert.True(OffTimelineMode.IsActiveFor(fixture.SaveFolder));
                Assert.Contains(logLines, l => l.Contains("[INFO][OffTimeline]")
                    && l.Contains("Timeline left by the teleport: committedRecordings=0 committedTrees=0 ledgerActions="));
                Assert.Equal(0, (int)StaticField("offTimelineEntryRecordings").GetValue(null));
                Assert.DoesNotContain(logLines, l => l.Contains("Off-timeline return timeline check:"));
                Assert.True(replayPending);
                Assert.False(CheatTeleportTestMode.HasEntryIntent);
                // The entry is announced by the replay's own outcome, not by the marked-save notice.
                Assert.DoesNotContain(NoticeSeamRow, rows);

                Assert.NotNull(written);
                Assert.Equal("True", written.GetValue(OffTimelineMode.MarkerKey));
                Assert.Equal(OffTimelineMode.ReturnSaveName, written.GetValue(OffTimelineMode.ReturnSaveKey));
                Assert.Equal("777.25", written.GetValue(OffTimelineMode.SinceUtKey));
                ConfigNode held = written.GetNode(OffTimelineMode.HeldNodeName);
                Assert.NotNull(held);
                ConfigNode expectedHeld = new ConfigNode(OffTimelineMode.HeldNodeName);
                ParsekScenario.CopyInertPassthroughNode(loaded, expectedHeld);
                Assert.Equal(expectedHeld.ToString(), held.ToString());
                // Nothing of the timeline sits flat on the marked node.
                Assert.Null(written.GetValue("parsekSaveFormat"));
                Assert.Null(written.GetNode("FUTURE_STORE"));
            }
        }

        // catches: a marked save loaded fresh running Parsek, rewriting its node, or saying
        // nothing (or saying it on every later scene change).
        [Fact]
        public void AMarkedSave_LoadedWithNoOffState_GoesInert_KeepsItsNode_AndSaysSoOncePerLoadEvent()
        {
            using (var fixture = new OffTimelineFixture(this))
            {
                fixture.WriteReturnSaveFile();
                ConfigNode marked = MarkedSaveNode();
                ConfigNode written = null;
                var scenario = new Scenario
                {
                    Kind = "Marked", Scene = GameScenes.SPACECENTER, PrimeWithColdLoad = false,
                    AfterLoad = () => written = fixture.SaveNow(),
                    SaveNode = () => marked.CreateCopy(),
                };

                List<string> rows = RunScenario(scenario);

                Assert.Equal("classified <none>", rows[0]);
                Assert.Contains("call ParsekScenario.StashInertGameModeNode", rows);
                Assert.True(OffTimelineMode.IsActiveFor(fixture.SaveFolder));
                Assert.Equal(1, rows.Count(r => r == NoticeSeamRow));
                Assert.Equal(new[] { OffTimelineMode.FormatOffSaveNotice(OffTimelineMode.ReturnSaveName, true) },
                    fixture.Notices);
                ConfigNode expected = fixture.NewSaveTarget();
                ParsekScenario.CopyInertPassthroughNode(marked, expected);
                Assert.Equal(expected.ToString(), written.ToString());

                // The next scene of that game loads the same marked node: quiet, still inert.
                var sceneChange = new Scenario
                {
                    Kind = "Marked", Scene = GameScenes.FLIGHT, PrimeWithColdLoad = false,
                    SaveNode = () => written.CreateCopy(),
                };
                List<string> again = RunScenario(sceneChange);
                Assert.Equal("classified <none>", again[0]);
                Assert.DoesNotContain(NoticeSeamRow, again);
                Assert.Single(fixture.Notices);
                Assert.True(OffTimelineMode.IsActiveFor(fixture.SaveFolder));
            }
        }

        // catches: a Revert to Launch off the timeline staying silent (the next flight looks like a
        // real one and is not recorded; owner, 2026-12-29), saying it again on the next scene, or
        // a revert to the editor saying it too.
        [Fact]
        public void ARevertToLaunch_OffTheTimeline_SaysOnceThatParsekIsOff()
        {
            using (var fixture = new OffTimelineFixture(this))
            {
                fixture.WriteReturnSaveFile();
                try
                {
                    Scenario Load(RevertKind revert) => new Scenario
                    {
                        Kind = "Marked", Scene = GameScenes.FLIGHT, LastOnSaveScene = GameScenes.FLIGHT,
                        PrimeWithColdLoad = false,
                        Arm = () =>
                        {
                            OffTimelineMode.Enter(fixture.SaveFolder, OffTimelineMode.ReturnSaveName, 500.0, "test");
                            RevertDetector.SetPendingForTesting(revert);
                        },
                        SaveNode = () => MarkedSaveNode(),
                    };

                    List<string> rows = RunScenario(Load(RevertKind.Launch));

                    Assert.Equal("classified <none>", rows[0]);
                    Assert.Equal(1, rows.Count(r => r == NoticeSeamRow));
                    Assert.Equal(new[] { OffTimelineMode.FormatOffSaveNotice(OffTimelineMode.ReturnSaveName, true) },
                        fixture.Notices);
                    Assert.Contains(logLines, l => l.Contains("[INFO][OffTimeline]")
                        && l.Contains("Revert to Launch stays off the timeline"));
                    // Taken by its own load, so no later load sees it.
                    Assert.Equal(RevertKind.None, RevertDetector.PendingKind);

                    Assert.DoesNotContain(NoticeSeamRow, RunScenario(Load(RevertKind.None)));
                    Assert.DoesNotContain(NoticeSeamRow, RunScenario(Load(RevertKind.Prelaunch)));
                    Assert.Single(fixture.Notices);
                    Assert.True(OffTimelineMode.IsActiveFor(fixture.SaveFolder));
                }
                finally
                {
                    RevertDetector.ResetForTesting();
                }
            }
        }

        // catches: a dropped entry intent (this load is not the return save's flight) leaving the
        // player with no word that the teleport they confirmed never ran.
        [Fact]
        public void ADroppedEntryIntent_LoadsAsUsual_AndTellsThePlayerTheTeleportDidNotRun()
        {
            using (var fixture = new OffTimelineFixture(this))
            {
                var teleport = CapturedTeleport.ForSetOrbit("Set Orbit button", 1, 0.1, 700000, 5, 10, 0.5, 20, 0);
                var scenario = new Scenario
                {
                    Kind = "Cold", Scene = GameScenes.FLIGHT, LastOnSaveScene = GameScenes.FLIGHT,
                    PrimeWithColdLoad = false,
                    Arm = () =>
                    {
                        // Armed for one game; the load runs under another.
                        Game armedFor = (Game)FormatterServices.GetUninitializedObject(typeof(Game));
                        CheatTeleportTestMode.ArmEntryIntent(fixture.SaveFolder, OffTimelineMode.ReturnSaveName,
                            armedFor, teleport, 777.25);
                        HighLogic.CurrentGame = (Game)FormatterServices.GetUninitializedObject(typeof(Game));
                    },
                    SaveNode = () => UnmarkedSaveNode(),
                };

                List<string> rows = RunScenario(scenario);

                Assert.Equal("classified early=Cold refined=Cold", rows[0]);
                Assert.False(OffTimelineMode.IsAnyActive);
                Assert.False(CheatTeleportTestMode.HasEntryIntent);
                Assert.False(CheatTeleportTestMode.HasPendingReplay);
                Assert.Contains(logLines, l => l.Contains("[WARN][CheatTeleport]")
                    && l.Contains("Teleport entry intent dropped: reason=NotTheReturnSaveLoad "));
                Assert.Equal(1, rows.Count(r => r == NoticeSeamRow));
                Assert.Equal(new[] { CheatTeleportTestMode.ReturnSaveNotLoadedMessage }, fixture.Notices);
            }
        }

        // catches: a marked-save notice that sends the player to a return save that is no longer
        // in the save folder (deleted, renamed, or a copied folder).
        [Fact]
        public void AMarkedSave_WhoseReturnSaveIsGone_PointsAtAnySaveFromBeforeTheTeleport()
        {
            using (var fixture = new OffTimelineFixture(this))
            {
                var scenario = new Scenario
                {
                    Kind = "Marked", Scene = GameScenes.SPACECENTER, PrimeWithColdLoad = false,
                    SaveNode = () => MarkedSaveNode(),
                };

                List<string> rows = RunScenario(scenario);

                Assert.Equal(1, rows.Count(r => r == NoticeSeamRow));
                string notice = Assert.Single(fixture.Notices);
                Assert.Equal(OffTimelineMode.FormatOffSaveNotice(OffTimelineMode.ReturnSaveName, false), notice);
                Assert.Contains("Load any save from before the teleport", notice);
                Assert.DoesNotContain(OffTimelineMode.ReturnSaveName, notice);
                Assert.Contains(logLines, l => l.Contains("[INFO][OffTimeline]")
                    && l.Contains("Marked save names a return save that is not in the save folder"));
                Assert.True(OffTimelineMode.IsActiveFor(fixture.SaveFolder));
            }
        }

        // catches: an instance that loaded off the timeline running the full on-timeline save
        // (memory's timeline, unmarked, over the test world) once the main-menu transition
        // cleared the global off state while the instance still lives.
        [Fact]
        public void AnOffTimelineInstance_AfterTheMainMenuClear_StillWritesItsMarkedNode()
        {
            using (var fixture = new OffTimelineFixture(this))
            {
                ConfigNode marked = MarkedSaveNode();
                ConfigNode written = null;
                bool offAfterMenu = true;
                var scenario = new Scenario
                {
                    Kind = "Marked", Scene = GameScenes.SPACECENTER, PrimeWithColdLoad = false,
                    AfterLoad = () =>
                    {
                        typeof(ParsekScenario)
                            .GetMethod("OnMainMenuTransition", BindingFlags.NonPublic | BindingFlags.Instance)
                            .Invoke(ParsekScenario.Instance, new object[] { GameScenes.MAINMENU });
                        offAfterMenu = OffTimelineMode.IsAnyActive;
                        written = fixture.SaveNow();
                    },
                    SaveNode = () => marked.CreateCopy(),
                };

                List<string> rows = RunScenario(scenario);

                Assert.Contains("call ParsekScenario.StashInertGameModeNode", rows);
                Assert.False(offAfterMenu);
                ConfigNode expected = fixture.NewSaveTarget();
                ParsekScenario.CopyInertPassthroughNode(marked, expected);
                Assert.Equal(expected.ToString(), written.ToString());
                Assert.True(OffTimelineMode.IsMarked(written));
                Assert.Contains(logLines, l => l.Contains("[INFO][Scenario]")
                    && l.Contains("OnSave: this instance loaded off the Parsek timeline and the off state was cleared since"));
            }
        }

        // catches (the mirror): an instance whose own load ran Parsek on the timeline writing an
        // off-timeline marker because the global state reads off under it.
        [Fact]
        public void AnOnTimelineInstance_NeverWritesAMarkedNode_EvenWhenTheGateReadsOff()
        {
            using (var fixture = new OffTimelineFixture(this))
            {
                ConfigNode written = null;
                var scenario = new Scenario
                {
                    Kind = "Cold", Scene = GameScenes.SPACECENTER, PrimeWithColdLoad = false,
                    AfterLoad = () =>
                    {
                        OffTimelineMode.Enter(fixture.SaveFolder, OffTimelineMode.ReturnSaveName, 9.0, "test");
                        written = fixture.SaveNow();
                    },
                    SaveNode = () => UnmarkedSaveNode(),
                };

                List<string> rows = RunScenario(scenario);

                Assert.Equal("classified early=Cold refined=Cold", rows[0]);
                Assert.NotNull(written);
                Assert.False(OffTimelineMode.IsMarked(written));
                Assert.Null(written.GetValue(OffTimelineMode.MarkerKey));
                Assert.Empty(written.GetNodes(OffTimelineMode.HeldNodeName));
                Assert.Contains(logLines, l => l.Contains("[WARN][Scenario]")
                    && l.Contains("this instance loaded on the timeline, so no off-timeline marker"));
            }
        }

        // catches: a marked save of another folder read as "already off, stay quiet" (no notice)
        // or as a return (Parsek running over a test-world node), when the state names the save
        // the player left.
        [Fact]
        public void AMarkedSave_OfAnotherFolderThanTheOffState_TakesTheStateOver_AndAnnounces()
        {
            using (var fixture = new OffTimelineFixture(this))
            {
                const string otherFolder = "parsek-offtimeline-other";
                var scenario = new Scenario
                {
                    Kind = "Marked", Scene = GameScenes.SPACECENTER, PrimeWithColdLoad = false,
                    Arm = () => OffTimelineMode.Enter(otherFolder, OffTimelineMode.ReturnSaveName, 10.0, "test"),
                    SaveNode = () => MarkedSaveNode(),
                };

                List<string> rows = RunScenario(scenario);

                Assert.Equal("classified <none>", rows[0]);
                Assert.Contains("call ParsekScenario.StashInertGameModeNode", rows);
                Assert.Equal(1, rows.Count(r => r == NoticeSeamRow));
                Assert.True(OffTimelineMode.IsActiveFor(fixture.SaveFolder));
                Assert.False(OffTimelineMode.IsActiveFor(otherFolder));
                Assert.Contains(logLines, l => l.Contains("[INFO][OffTimeline]")
                    && l.Contains("Off the Parsek timeline: save='" + fixture.SaveFolder + "'")
                    && l.Contains("(replaces save '" + otherFolder + "')"));
                Assert.Empty(fixture.GravityRestores);
            }
        }

        // catches: an unmarked save of another folder taken for the off save's return (a cold
        // reason it is not) or left inert by a state that names the other save.
        [Fact]
        public void AnUnmarkedSave_OfAnotherFolderThanTheOffState_DropsTheState_AndLoadsAsUsual()
        {
            using (var fixture = new OffTimelineFixture(this))
            {
                const string otherFolder = "parsek-offtimeline-other";
                var scenario = new Scenario
                {
                    Kind = "Cold", Scene = GameScenes.SPACECENTER, PrimeWithColdLoad = false,
                    Arm = () => OffTimelineMode.Enter(otherFolder, OffTimelineMode.ReturnSaveName, 10.0, "test"),
                    SaveNode = () => UnmarkedSaveNode(),
                };

                List<string> rows = RunScenario(scenario);

                Assert.Equal("classified early=Cold refined=Cold", rows[0]);
                string classified = logLines.Single(l => l.Contains("Load classified:"));
                Assert.DoesNotContain("coldReason=" + LoadReconcilePolicy.ColdReasonOffTimelineReturn, classified);
                Assert.False(OffTimelineMode.IsAnyActive);
                Assert.Equal("timing phase=vessel-names-apply status=completed", rows.Last());
                Assert.Empty(fixture.GravityRestores);
            }
        }

        /// <summary>A timeline PARSEK node: values and child nodes, in the order stock writes them.</summary>
        private static ConfigNode UnmarkedSaveNode()
        {
            var node = new ConfigNode("SCENARIO");
            node.AddValue("name", "ParsekScenario");
            node.AddValue("scene", "7, 8, 5, 6");
            node.AddValue("parsekSaveFormat", "1");
            ConfigNode future = node.AddNode("FUTURE_STORE");
            future.AddValue("a", "1");
            node.AddNode("ROUTES");
            return node;
        }

        /// <summary>A save written off the timeline: the marker keys and the held timeline.</summary>
        private static ConfigNode MarkedSaveNode()
        {
            ConfigNode marked = OffTimelineMode.BuildMarkedNode(UnmarkedSaveNode(), OffTimelineMode.ReturnSaveName, 640.5);
            var node = new ConfigNode("SCENARIO");
            node.AddValue("name", "ParsekScenario");
            node.AddValue("scene", "7, 8, 5, 6");
            ParsekScenario.CopyInertPassthroughNode(marked, node);
            return node;
        }

        /// <summary>
        /// Owns the save folder, the CAREER mode override (the off-timeline step runs only in an
        /// active game), the gravity restore seam, the replay's clock seams and the notice seam
        /// in the off-timeline step for one fact.
        /// </summary>
        private sealed class OffTimelineFixture : IDisposable
        {
            private readonly ParsekScenarioOnLoadStepOrderTests owner;
            private readonly HighLogic priorHighLogic;
            private readonly object priorLastSaveFolder;
            private readonly string saveRoot;
            internal readonly string SaveFolder;
            internal readonly List<string> GravityRestores = new List<string>();
            internal static List<string> NoticeSink;
            internal readonly List<string> Notices = new List<string>();

            internal OffTimelineFixture(ParsekScenarioOnLoadStepOrderTests owner)
            {
                this.owner = owner;
                // HighLogic.SaveFolder reads and writes HighLogic.fetch, which is null headless.
                priorHighLogic = HighLogic.fetch;
                HighLogic.fetch = BackgroundRecorderCharacterizationSupport.Alive<HighLogic>();
                priorLastSaveFolder = StaticField("lastSaveFolder").GetValue(null);
                SaveFolder = "parsek-offtimeline-" + Guid.NewGuid().ToString("N");
                saveRoot = Path.Combine(Path.GetTempPath(), SaveFolder);
                Directory.CreateDirectory(saveRoot);
                HighLogic.SaveFolder = SaveFolder;
                RecordingPaths.SaveRootOverrideForTesting = saveRoot;
                ParsekGameModeGate.ResetForTesting();
                ParsekGameModeGate.ModeOverrideForTesting = Game.Modes.CAREER;
                CheatTeleportTestMode.ResetForTesting();
                ParsekScenario.ResetOffTimelineReturnCheckForTesting();
                CheatTeleportTestMode.RealtimeForTesting = () => 50f;
                CheatTeleportTestMode.PostInitStateForTesting = () => null;
                GravityHackDetector.RestoreOverrideForTesting = site => { GravityRestores.Add(site); return 0; };
                NoticeSink = Notices;
                // QueueNoticeForSettledScene starts a Unity coroutine: swapped where the step posts it.
                owner.harmony.Patch(
                    AccessTools.Method(typeof(ParsekScenario), "ApplyOffTimelineStateOnLoad"),
                    transpiler: new HarmonyMethod(typeof(OffTimelineFixture), nameof(TranspileNotice)));
                owner.harmony.Patch(
                    AccessTools.Method(typeof(ParsekScenario), "QueuePracticeNotice"),
                    transpiler: new HarmonyMethod(typeof(OffTimelineFixture), nameof(TranspilePracticeNotice)));
            }

            public static IEnumerable<CodeInstruction> TranspileNotice(IEnumerable<CodeInstruction> instructions)
            {
                MethodInfo notice = AccessTools.Method(typeof(ParsekHarmony), nameof(ParsekHarmony.QueueNoticeForSettledScene));
                foreach (CodeInstruction instruction in instructions)
                {
                    if ((instruction.opcode == System.Reflection.Emit.OpCodes.Call
                            || instruction.opcode == System.Reflection.Emit.OpCodes.Callvirt)
                        && Equals(instruction.operand, notice))
                        instruction.operand = AccessTools.Method(typeof(OffTimelineFixture), nameof(NoticeSeam));
                    yield return instruction;
                }
            }

            public static IEnumerable<CodeInstruction> TranspilePracticeNotice(IEnumerable<CodeInstruction> instructions)
            {
                return instructions.MethodReplacer(
                    AccessTools.Method(typeof(ParsekHarmony), nameof(ParsekHarmony.QueueNoticeWhileWanted)),
                    AccessTools.Method(typeof(OffTimelineFixture), nameof(PracticeNoticeSeam)));
            }

            /// <summary>Asked by the poster when the last practice notice is about to show.</summary>
            internal static Func<GameScenes, bool> LastNoticeStillWanted;

            public static void PracticeNoticeSeam(string notice, Func<GameScenes, bool> stillWanted)
            {
                LastNoticeStillWanted = stillWanted;
                NoticeSeam(notice);
            }

            public static void NoticeSeam(string notice)
            {
                StepRecorder.QueueNoticeSeam(notice);
                NoticeSink?.Add(notice);
            }

            /// <summary>Puts the return save file in the save folder, as the entry writes it.</summary>
            internal void WriteReturnSaveFile(string name = OffTimelineMode.ReturnSaveName)
            {
                File.WriteAllText(Path.Combine(saveRoot, name + ".sfs"), "GAME\n{\n}\n");
            }

            internal string SaveRoot => saveRoot;

            internal ConfigNode NewSaveTarget()
            {
                // What stock's ScenarioModule.Save writes before OnSave.
                var target = new ConfigNode("SCENARIO");
                target.AddValue("name", "ParsekScenario");
                target.AddValue("scene", "7, 8, 5, 6");
                return target;
            }

            /// <summary>The live scenario's OnSave into a fresh target (read inside AfterLoad).</summary>
            internal ConfigNode SaveNow()
            {
                ConfigNode target = NewSaveTarget();
                ParsekScenario.Instance.OnSave(target);
                return target;
            }

            public void Dispose()
            {
                NoticeSink = null;
                LastNoticeStillWanted = null;
                GravityHackDetector.RestoreOverrideForTesting = null;
                CheatTeleportTestMode.ResetForTesting();
                ParsekScenario.ResetOffTimelineReturnCheckForTesting();
                ParsekGameModeGate.ResetForTesting();
                RecordingPaths.SaveRootOverrideForTesting = null;
                HighLogic.fetch = priorHighLogic;
                HighLogic.CurrentGame = null;
                StaticField("lastSaveFolder").SetValue(null, priorLastSaveFolder);
                StaticField("initialLoadDone").SetValue(null, false);
                ResetStatics();
                try { Directory.Delete(saveRoot, true); } catch { }
            }
        }
    }
}
