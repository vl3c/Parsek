using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// A KRASH practice flight (design-teleport-test-mode.md 14) through the real
    /// <c>ParsekScenario.OnLoad</c>, headless: Parsek is off while KRASH's flag is on in the loaded
    /// game, every save made meanwhile is a practice save, and the save KRASH loads back returns to
    /// the timeline through a full Cold load dated by that save.
    /// </summary>
    public partial class ParsekScenarioOnLoadStepOrderTests
    {
        private const string CollectorRow = "arg collector ";

        // catches: a practice that joins the timeline (the todo's fault), a node the save loses, or
        // a message nobody needs right after the player pressed KRASH's button.
        [Fact]
        public void APracticeFlight_StartedFromTheEditor_GoesInert_MarksTheNode_AndSaysNothing()
        {
            using (var fixture = new OffTimelineFixture(this))
            {
                ConfigNode loaded = UnmarkedSaveNode();
                ConfigNode written = null;
                List<string> rows = RunScenario(new Scenario
                {
                    Kind = "Practice", Scene = GameScenes.FLIGHT, PrimeWithColdLoad = false, LastOnSaveScene = GameScenes.EDITOR,
                    Arm = () => { StaticField("initialLoadDone").SetValue(null, true); LoadGameWith(true, 640.5); },
                    AfterLoad = () => written = fixture.SaveNow(),
                    SaveNode = () => loaded.CreateCopy(),
                });

                Assert.Equal("classified <none>", rows[0]);
                Assert.Contains("call ParsekScenario.StashInertGameModeNode", rows);
                Assert.DoesNotContain("phase load-classify", rows);
                Assert.DoesNotContain(rows, r => r.StartsWith("threw ", StringComparison.Ordinal));
                Assert.Empty(fixture.Notices);
                Assert.True(OffTimelineMode.IsActiveFor(fixture.SaveFolder));
                Assert.Equal(OffTimelineCause.Practice, OffTimelineMode.ActiveCause);
                Assert.Contains(logLines, l => l.Contains("[INFO][OffTimeline]") && l.Contains("cause=Practice")
                    && l.Contains("returnSave='KRASHRevert'") && l.Contains("reason=KRASH practice flight started"));
                Assert.Contains(logLines, l => l.Contains("Timeline left by the practice flight: committedRecordings=0"));

                Assert.True(OffTimelineMode.IsMarked(written));
                Assert.Equal(OffTimelineCause.Practice, OffTimelineMode.ReadCause(written));
                Assert.Equal("KRASHRevert", written.GetValue(OffTimelineMode.ReturnSaveKey));
                Assert.Equal("640.5", written.GetValue(OffTimelineMode.SinceUtKey));
                var expectedHeld = new ConfigNode(OffTimelineMode.HeldNodeName);
                ParsekScenario.CopyInertPassthroughNode(loaded, expectedHeld);
                Assert.Equal(expectedHeld.ToString(), written.GetNode(OffTimelineMode.HeldNodeName).ToString());
                Assert.Null(written.GetNode("ROUTES"));
            }
        }

        // catches: a practice's loads and saves collecting, moving or rewriting the timeline's own
        // files, also after KSP was quit in the middle and opens again on the practice.
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void DuringAPractice_ParseksFilesAreNeverTouched(bool gameOpenedOnIt)
        {
            using (var fixture = new OffTimelineFixture(this))
            {
                // No save names one of these: a normal cold load would move or delete them.
                string recordings = Path.Combine(fixture.SaveRoot, "Parsek", "Recordings");
                string points = Path.Combine(fixture.SaveRoot, "Parsek", "RewindPoints");
                string saves = Path.Combine(fixture.SaveRoot, "Parsek", "Saves");
                foreach (string dir in new[] { recordings, points, saves })
                    Directory.CreateDirectory(dir);
                File.WriteAllText(Path.Combine(recordings, "rec_a.prec"), "a");
                File.WriteAllText(Path.Combine(recordings, "rec_a_vessel.craft"), "b");
                File.WriteAllText(Path.Combine(points, "rp_a.sfs.gz"), "c");
                File.WriteAllText(Path.Combine(saves, "parsek_rw_a.sfs.gz"), "d");
                fixture.WriteReturnSaveFile("KRASHRevert");
                fixture.WriteReturnSaveFile("persistent");
                string before = FolderContent(fixture.SaveRoot);

                ConfigNode node = UnmarkedSaveNode();
                foreach (GameScenes scene in new[]
                    { GameScenes.FLIGHT, GameScenes.SPACECENTER, GameScenes.EDITOR, GameScenes.TRACKSTATION })
                {
                    ConfigNode written = null;
                    List<string> rows = RunScenario(new Scenario
                    {
                        Kind = "Practice", Scene = scene, PrimeWithColdLoad = false, LastOnSaveScene = GameScenes.EDITOR,
                        Arm = () => { StaticField("initialLoadDone").SetValue(null, !gameOpenedOnIt); LoadGameWith(true, 700); },
                        AfterLoad = () => written = fixture.SaveNow(),
                        SaveNode = () => node.CreateCopy(),
                    });
                    Assert.DoesNotContain(rows, r => r.StartsWith(CollectorRow, StringComparison.Ordinal));
                    Assert.Equal(before, FolderContent(fixture.SaveRoot));
                    Assert.True(OffTimelineMode.IsMarked(written));
                    node = written;
                }
            }
        }

        // catches: quitting KSP between the launch and the first save of the flight. That save
        // holds the timeline unmarked beside KRASH's flag; read as the timeline, Parsek would run
        // in the practice. KRASH restores the career moments later, so the notice must not outlive it.
        [Fact]
        public void AGameOpenedInAPractice_GoesInert_AndItsNoticeEndsWithTheReturn()
        {
            using (var fixture = new OffTimelineFixture(this))
            {
                fixture.WriteReturnSaveFile("KRASHRevert");
                List<string> rows = RunScenario(new Scenario
                {
                    Kind = "Practice", Scene = GameScenes.SPACECENTER, PrimeWithColdLoad = false,
                    Arm = () => LoadGameWith(true, 640.5),
                    SaveNode = () => UnmarkedSaveNode(),
                });

                Assert.Equal("classified <none>", rows[0]);
                Assert.True(OffTimelineMode.IsActiveFor(fixture.SaveFolder));
                Assert.Equal(new[] { OffTimelineMode.FormatPracticeNotice("KRASHRevert", true) }, fixture.Notices);
                Func<GameScenes, bool> stillWanted = OffTimelineFixture.LastNoticeStillWanted;
                Assert.True(stillWanted(GameScenes.SPACECENTER));

                List<string> back = RunScenario(new Scenario
                {
                    Kind = "Return", Scene = GameScenes.SPACECENTER, PrimeWithColdLoad = false,
                    Arm = () => LoadGameWith(false, 640.5),
                    SaveNode = () => UnmarkedSaveNode(),
                });

                Assert.Equal("classified early=Cold refined=Cold", back[0]);
                Assert.False(OffTimelineMode.IsAnyActive);
                Assert.False(stillWanted(GameScenes.SPACECENTER));
                Assert.Single(fixture.Notices);
                // Opened in the practice: memory never held the timeline, so there is nothing to compare.
                Assert.Contains(logLines, l => l.Contains("Off-timeline return timeline check:")
                    && l.Contains(" equal=unknown"));
            }
        }

        // catches: the return classified in-session (memory's timeline with the start's rows on it),
        // and everything done in the editor afterwards dated by the end of the practice.
        [Fact]
        public void TheSaveKrashLoadsBack_IsAFullColdLoad_AndPutsTheEditorClockBack()
        {
            using (var fixture = new OffTimelineFixture(this))
            {
                double clock = double.NaN;
                List<string> rows = RunScenario(new Scenario
                {
                    Kind = "Return", Scene = GameScenes.EDITOR, LastOnSaveScene = GameScenes.FLIGHT,
                    PrimeWithColdLoad = true,
                    Arm = () =>
                    {
                        OffTimelineMode.Enter(fixture.SaveFolder, "KRASHRevert", 640.5, "test", OffTimelineCause.Practice);
                        StaticField("offTimelineEntryRecordings").SetValue(null, 0);
                        StaticField("offTimelineEntryTrees").SetValue(null, 0);
                        StaticField("offTimelineEntryLedgerActions").SetValue(null, 997);
                        StaticField("initialLoadDone").SetValue(null, true);
                        InstallPlanetarium(5000.0);
                        LoadGameWith(false, 640.5);
                    },
                    AfterLoad = () => clock = Planetarium.GetUniversalTime(),
                    SaveNode = () => UnmarkedSaveNode(),
                });

                Assert.Equal("classified early=Cold refined=Cold", rows[0]);
                Assert.DoesNotContain(rows, r => r.StartsWith("threw ", StringComparison.Ordinal));
                Assert.Contains(" coldReason=" + LoadReconcilePolicy.ColdReasonOffTimelineReturn + " ",
                    logLines.Single(l => l.Contains("Load classified:")));
                Assert.Equal(640.5, clock);
                Assert.Contains(logLines, l => l.Contains("[INFO][OffTimeline]")
                    && l.Contains("Editor clock put back to the loaded save's: 5000.00 -> 640.50"));
                Assert.False(OffTimelineMode.IsAnyActive);
                Assert.Empty(fixture.Notices);
                // The price KRASH took back at the start is on memory's ledger only, by design.
                string check = logLines.Single(l => l.Contains("Off-timeline return timeline check:"));
                Assert.Contains("[INFO][OffTimeline]", check);
                Assert.Contains(" equal=true loadStatus=completed", check);
                Assert.Contains("(not compared:", check);
                Assert.False((bool)StaticField("offTimelineReturnCheckSkipsLedger").GetValue(null));
            }
        }

        // catches: a part bought after Revert to VAB dated by the end of the flight that was taken back (todo
        // EDITOR-CLOCK-LATE-AFTER-REVERT), or the clock of a flight, a Space Center or a save Parsek is off in moved.
        [Theory]
        [InlineData(GameScenes.EDITOR, false, 640.5)]
        [InlineData(GameScenes.FLIGHT, false, 5000.0)]
        [InlineData(GameScenes.SPACECENTER, false, 5000.0)]
        [InlineData(GameScenes.EDITOR, true, 5000.0)]
        public void ALoadIntoTheEditor_PutsItsClockBackToTheSave(GameScenes scene, bool practice, double expected)
        {
            using (new OffTimelineFixture(this))
            {
                double clock = double.NaN;
                List<string> rows = RunScenario(new Scenario
                {
                    Kind = "StockRevert", Scene = scene, LastOnSaveScene = GameScenes.FLIGHT, PreChangeUT = 5000.0,
                    Arm = () =>
                    {
                        if (!practice)
                            RevertDetector.SetPendingForTesting(RevertKind.Prelaunch);
                        InstallPlanetarium(5000.0);
                        LoadGameWith(practice, 640.5);
                    },
                    AfterLoad = () => clock = Planetarium.GetUniversalTime(),
                });

                Assert.DoesNotContain(rows, r => r.StartsWith("threw ", StringComparison.Ordinal));
                Assert.Equal(practice, rows[0] == "classified <none>");
                Assert.Equal(expected, clock);
            }
        }

        // catches: a quicksave or autosave of a practice, loaded after the practice, taken for the
        // timeline; or its message naming the KRASH save that the practice's end deleted.
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void ASaveMadeInAPractice_LoadedLater_IsPracticeAgain_AndNamesNoDeletedSave(bool flagStillOn)
        {
            using (var fixture = new OffTimelineFixture(this))
            {
                ConfigNode marked = PracticeSaveNode();
                ConfigNode written = null;
                List<string> rows = RunScenario(new Scenario
                {
                    Kind = "Marked", Scene = GameScenes.FLIGHT, LastOnSaveScene = GameScenes.SPACECENTER,
                    PrimeWithColdLoad = true,
                    Arm = () => LoadGameWith(flagStillOn, 900),
                    AfterLoad = () => written = fixture.SaveNow(),
                    SaveNode = () => marked.CreateCopy(),
                });

                Assert.Equal("classified <none>", rows[0]);
                Assert.Equal(OffTimelineCause.Practice, OffTimelineMode.ActiveCause);
                string notice = Assert.Single(fixture.Notices);
                Assert.Equal(OffTimelineMode.FormatPracticeNotice(null, false), notice);
                Assert.DoesNotContain("KRASHRevert", notice);
                ConfigNode expected = fixture.NewSaveTarget();
                ParsekScenario.CopyInertPassthroughNode(marked, expected);
                Assert.Equal(expected.ToString(), written.ToString());

                // Its next scenes stay quiet while nothing changes.
                RunScenario(new Scenario
                {
                    Kind = "Marked", Scene = GameScenes.SPACECENTER, PrimeWithColdLoad = false,
                    Arm = () => LoadGameWith(flagStillOn, 900), SaveNode = () => written.CreateCopy(),
                });
                Assert.Single(fixture.Notices);
            }
        }

        // The stuck case: KRASH's save is gone (or KRASH is), so the practice ends and nothing
        // brings the career back. catches: Parsek staying off with no word, a word on every scene
        // change, and a normal save loaded afterwards not bringing Parsek back.
        [Fact]
        public void APracticeThatEndsWithoutAReturn_SaysSoOnce_AndANormalSaveBringsParsekBack()
        {
            using (var fixture = new OffTimelineFixture(this))
            {
                OffTimelineMode.Enter(fixture.SaveFolder, "KRASHRevert", 640.5, "test", OffTimelineCause.Practice);
                foreach (GameScenes scene in new[] { GameScenes.SPACECENTER, GameScenes.EDITOR, GameScenes.SPACECENTER })
                {
                    List<string> rows = RunScenario(new Scenario
                    {
                        Kind = "Marked", Scene = scene, PrimeWithColdLoad = false, LastOnSaveScene = GameScenes.FLIGHT,
                        Arm = () => LoadGameWith(false, 900), SaveNode = PracticeSaveNode,
                    });
                    Assert.Equal("classified <none>", rows[0]);
                    Assert.Equal(new[] { OffTimelineMode.FormatPracticeNotice(null, false) }, fixture.Notices);
                }

                // KRASH uninstalled: its scenario data is not even in the older save.
                List<string> back = RunScenario(new Scenario
                {
                    Kind = "Return", Scene = GameScenes.SPACECENTER, PrimeWithColdLoad = false,
                    Arm = () => LoadGameWith(null, 100), SaveNode = () => UnmarkedSaveNode(),
                });
                Assert.Equal("classified early=Cold refined=Cold", back[0]);
                Assert.False(OffTimelineMode.IsAnyActive);
                Assert.Single(fixture.Notices);
            }
        }

        // KRASH uninstalled in the middle: stock keeps its flag in the save for good.
        [Fact]
        public void AStuckPractice_WhoseKrashSaveIsStillThere_NamesIt()
        {
            using (var fixture = new OffTimelineFixture(this))
            {
                fixture.WriteReturnSaveFile("KRASHRevert");
                RunScenario(new Scenario
                {
                    Kind = "Marked", Scene = GameScenes.SPACECENTER, PrimeWithColdLoad = false,
                    Arm = () => LoadGameWith(true, 900), SaveNode = PracticeSaveNode,
                });
                Assert.Contains("Load 'KRASHRevert' or an older save", Assert.Single(fixture.Notices));
            }
        }

        /// <summary>The game being loaded: KRASH's stored scenario data (null = never installed)
        /// and the save's own clock.</summary>
        private static void LoadGameWith(bool? practiceFlag, double saveUT)
        {
            var game = (Game)FormatterServices.GetUninitializedObject(typeof(Game));
            game.scenarios = new List<ProtoScenarioModule>();
            if (practiceFlag.HasValue)
            {
                var krash = new ConfigNode("SCENARIO");
                krash.AddValue("name", KrashPractice.ScenarioModuleName);
                krash.AddValue("scene", "5, 6, 7, 8, 5");
                krash.AddValue(KrashPractice.ActiveKey, practiceFlag.Value.ToString());
                krash.AddValue("selectedCostsCfg", "* Normal");
                game.scenarios.Add(new ProtoScenarioModule(krash));
            }
            game.flightState = (FlightState)FormatterServices.GetUninitializedObject(typeof(FlightState));
            game.flightState.protoVessels = new List<ProtoVessel>();
            game.flightState.universalTime = saveUT;
            HighLogic.CurrentGame = game;
        }

        private static ConfigNode PracticeSaveNode()
        {
            ConfigNode marked = OffTimelineMode.BuildMarkedNode(
                UnmarkedSaveNode(), null, 640.5, OffTimelineCause.Practice);
            var node = new ConfigNode("SCENARIO");
            node.AddValue("name", "ParsekScenario");
            node.AddValue("scene", "7, 8, 5, 6");
            ParsekScenario.CopyInertPassthroughNode(marked, node);
            return node;
        }

        private static string FolderContent(string root)
        {
            return string.Join("\n", Directory.GetFiles(root, "*", SearchOption.AllDirectories)
                .OrderBy(f => f, StringComparer.Ordinal)
                .Select(f => f + " " + File.GetLastWriteTimeUtc(f).Ticks + " " + File.ReadAllText(f)));
        }
    }
}
