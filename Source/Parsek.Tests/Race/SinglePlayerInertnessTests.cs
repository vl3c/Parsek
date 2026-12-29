using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using Parsek.Patches;
using Parsek.TestCommands;
using Parsek.Tests.Generators;
using Xunit;

namespace Parsek.Tests.Race
{
    /// <summary>
    /// Multiplayer design 15.8 (plan T-10): with the feature compiled in, a single-player game is
    /// the game it was. The save writers' output is byte-identical around every race entry point,
    /// no race node or folder appears, and the log gains the one gate line per scene. The same with
    /// a race mark while Parsek is off in the save: the race's files stay as they are.
    ///
    /// <para>The entry points are derived from the source (<see cref="DeriveEntries"/>), and
    /// <see cref="Entries"/> must name exactly those: an entry a later task adds is red here until
    /// it reads the race gate first, or says why it cannot, and says how to invoke it.</para>
    /// </summary>
    [Collection("Sequential")]
    public class SinglePlayerInertnessTests : IDisposable
    {
        private const string Folder = "career";
        private readonly List<string> logLines = new List<string>();
        private readonly List<string> tempDirs = new List<string>();
        private readonly GameScenes originalScene;

        public SinglePlayerInertnessTests()
        {
            originalScene = HighLogic.LoadedScene;
            HighLogic.LoadedScene = GameScenes.SPACECENTER;
            SaveWriterDriver.ResetAllStores();
            // Another class's race can have left its space center in place, and the way back is a line of the log.
            RaceSites.Reconcile(SitesState.Stock, "test");
            FactCapture.ArmForLoadedSave(false, "test");
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekGameModeGate.ResetForTesting();
            ParsekGameModeGate.ModeOverrideForTesting = Game.Modes.CAREER;
            ParsekGameModeGate.SaveFolderOverrideForTesting = Folder;
            RaceGate.Clear(out _);
            RaceFreeze.ResetForTesting();
        }

        public void Dispose()
        {
            RaceSession.Current?.Detach();
            RaceSites.Reconcile(SitesState.Stock, "test");
            RaceGate.Clear(out _);
            RaceFreeze.ResetForTesting();
            ParsekGameModeGate.ResetForTesting();
            RecordingPaths.SaveRootOverrideForTesting = null;
            SaveWriterDriver.ResetAllStores();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
            HighLogic.LoadedScene = originalScene;
            foreach (string dir in tempDirs)
            {
                try { Directory.Delete(dir, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            }
        }

        // ------------------------------------------------------------------ the entry points

        /// <summary>One game as the entry points meet it.</summary>
        private sealed class Visit
        {
            public ConfigNode Mark;   // null in a single-player game
            public readonly ParsekRaceBoot Boot = new ParsekRaceBoot();
            public ParsekRaceScenario Module;

            public ParsekRaceBoot.GameFacts Facts()
            {
                return new ParsekRaceBoot.GameFacts
                {
                    HasGame = true,
                    RaceNode = Mark,
                    ActiveGameMode = true,
                    ParsekInert = ParsekGameModeGate.IsInertForCurrentGame,
                    SaveFolder = Folder,
                };
            }

            /// <summary>The race host at a scene request.</summary>
            public void Request(GameScenes scene)
            {
                Boot.DecideAtRequest(scene, Facts());
                RaceFreeze.WritesAllowed(out _);
            }

            /// <summary>The race host one frame after that scene's load.</summary>
            public void Loaded(GameScenes scene)
            {
                ParsekRaceBoot.ApplyAfterLoad(ParsekRaceBoot.DecideFor(Facts()), scene.ToString());
                Assert.Null(ParsekRaceBoot.ReconcileSession(false));
                RaceFreeze.WritesAllowed(out _);
            }
        }

        private sealed class Entry
        {
            /// <summary>Why it does not read the race gate first; null when it does.</summary>
            public string Ungated;
            /// <summary>Runs it, or the code behind its live reads; null when it does nothing but
            /// subscribe (its <see cref="Ungated"/> says so).</summary>
            public Action<Visit> Invoke;
        }

        private const string Subscribes = "adds or removes the gate's own handlers at the game's start and end; ";

        private const string GoesByTheFile = "goes by the mark in the save file it is handed: the main menu writes and reads one before "
            + "the gate has looked at it, and a save whose mark does not read must open too";

        private const string OnlyInASession = "heard only between RaceSession's Attach and Detach, which an active race alone gets";
        private const string LooksOnlyInASession = OnlyInASession + "; the category RaceLooks drives a dresser of its own in any save";

        private static readonly Dictionary<string, Entry> Entries = new Dictionary<string, Entry>(StringComparer.Ordinal)
        {
            { "ParsekRaceBoot.Awake", new Entry { Ungated = Subscribes + "no game exists" } },
            { "ParsekRaceBoot.OnDestroy", new Entry { Ungated = Subscribes + "no game exists" } },
            {
                "ParsekRaceBoot.OnSceneRequest", new Entry
                {
                    Ungated = "makes the gate's decision",
                    Invoke = v =>
                    {
                        foreach (GameScenes scene in new[]
                            { GameScenes.SPACECENTER, GameScenes.EDITOR, GameScenes.FLIGHT, GameScenes.TRACKSTATION })
                            v.Request(scene);
                    },
                }
            },
            {
                "ParsekRaceBoot.HandleGameAnnounced", new Entry
                {
                    Ungated = "runs before the gate's decision, which needs it: keeps the mark and the mode of the game stock announces",
                    Invoke = v =>
                    {
                        var game = new ConfigNode("GAME");
                        if (v.Mark != null)
                            game.AddNode(v.Mark);
                        Assert.Equal(v.Mark?.ToString(), ParsekRaceBoot.ReadAnnouncedGame(game).RaceNode?.ToString());
                    },
                }
            },
            {
                "ParsekRaceBoot.HandleLevelLoaded", new Entry
                {
                    Ungated = "makes the gate's decision again after the load",
                    Invoke = v => v.Loaded(GameScenes.SPACECENTER),
                }
            },
            { "ParsekRaceBoot.HandleDifficultyShown", new Entry { Invoke = v => HoldsTheOptionByTheMark() } },
            { "ParsekRaceBoot.HandleDifficultyClosed", new Entry { Invoke = v => HoldsTheOptionByTheMark() } },
            {
                "RaceLaunchGuardPatch.Prefix", new Entry
                {
                    Invoke = v => Assert.Equal(!RaceGate.HasRaceMark, RunPatch(typeof(RaceLaunchGuardPatch), "Prefix", "KKSite")),
                }
            },
            {
                "RaceLaunchSiteListPatch.Postfix", new Entry
                {
                    // Past the gate it reads stock's live list, which only the game has.
                    Invoke = v => { if (!RaceGate.HasRaceMark) RunPatch(typeof(RaceLaunchSiteListPatch), "Postfix"); },
                }
            },
            { "RaceCheatButtonPatch.Prefix", new Entry { Invoke = v => WithoutAMark(v, () => Assert.True(RaceCheatButtonPatch.Prefix(null, null, out _))) } },
            { "RaceCheatButtonPatch.Postfix", new Entry { Invoke = v => WithoutAMark(v, () => RaceCheatButtonPatch.Postfix(null, 0)) } },
            { "RaceCheatSwitchPatch.Prefix", new Entry { Invoke = v => WithoutAMark(v, () => Assert.True(RaceCheatSwitchPatch.Prefix(null, true))) } },
            { "RaceCheatAgencyPatch.Prefix", new Entry { Invoke = v => KeepsAPlayersCheats(v) } },
            { "RaceCheatThrowerPatch.Prefix", new Entry { Invoke = v => WithoutAMark(v, () => Assert.True(RaceCheatThrowerPatch.Prefix(null, true))) } },
            { "RaceCheatHeatPatch.Prefix", new Entry { Invoke = v => WithoutAMark(v, () => Assert.True(RaceCheatHeatPatch.Prefix(null, false))) } },
            { "RaceCheatPhysicsPatch.Prefix", new Entry { Invoke = v => WithoutAMark(v, () => Assert.True(RaceCheatPhysicsPatch.Prefix(null, null))) } },
            { "RaceCheatGravityPatch.Prefix", new Entry { Invoke = v => WithoutAMark(v, () => Assert.True(RaceCheatGravityPatch.Prefix(null, true))) } },
            { "RaceQuickloadGuardPatch.Prefix", new Entry { Invoke = v => WithoutAMark(v, () => Assert.Equal(true, RunPatch(typeof(RaceQuickloadGuardPatch), "Prefix", new ConfigNode()))) } },
            { "RaceSpaceCenterLoadGuardPatch.Prefix", new Entry { Invoke = v => WithoutAMark(v, () => Assert.Equal(true, RunPatch(typeof(RaceSpaceCenterLoadGuardPatch), "Prefix", new ConfigNode()))) } },
            { "RaceSaveLockScopePatch.Prefix", new Entry { Ungated = GoesByTheFile, Invoke = LocksNoSaveWithoutAMark } },
            { "RaceSaveLockScopePatch.Finalizer", new Entry { Ungated = GoesByTheFile, Invoke = LocksNoSaveWithoutAMark } },
            { "RaceSaveLockGamePatch.Postfix", new Entry { Ungated = GoesByTheFile, Invoke = LocksNoSaveWithoutAMark } },
            { "RaceSaveLockBackupPatch.Prefix", new Entry { Ungated = GoesByTheFile, Invoke = LocksNoSaveWithoutAMark } },
            { "RaceSaveLockBackupPatch.Finalizer", new Entry { Ungated = GoesByTheFile, Invoke = LocksNoSaveWithoutAMark } },
            { "RaceSaveUnlockFilePatch.Postfix", new Entry { Ungated = GoesByTheFile, Invoke = LocksNoSaveWithoutAMark } },
            { "RaceSaveUnlockGamePatch.Prefix", new Entry { Ungated = GoesByTheFile, Invoke = LocksNoSaveWithoutAMark } },
            { "RaceSaveListWritePatch.Prefix", new Entry { Ungated = GoesByTheFile, Invoke = LocksNoSaveWithoutAMark } },
            { "RaceSaveListWritePatch.Finalizer", new Entry { Ungated = GoesByTheFile, Invoke = LocksNoSaveWithoutAMark } },
            { "RaceSaveListReadPatch.Postfix", new Entry { Ungated = GoesByTheFile, Invoke = LocksNoSaveWithoutAMark } },
            {
                "ParsekRaceMenu.Start", new Entry
                {
                    Ungated = "puts the Singleplayer / Multiplayer window behind Start New at the main menu; no game exists",
                    // What it waits for; the button itself needs the game.
                    Invoke = v => Assert.True(ParsekRaceMenu.IsStillEmpty(null)),
                }
            },
            {
                "ParsekRaceMenu.OnDestroy", new Entry
                {
                    Ungated = "closes that window when the main menu goes away",
                    Invoke = v => new ParsekRaceMenu().OnDestroy(),
                }
            },
            {
                "RaceLoadGatePatch.Prefix", new Entry
                {
                    Ungated = "runs before the gate's decision for the game it may turn back; a game without a mark starts after one look",
                    Invoke = v => { if (v.Mark == null) Assert.Null(ParsekRaceBoot.RefuseStart(v.Facts(), "SPACECENTER",
                        link => throw new InvalidOperationException("the parts were asked about"))); },
                }
            },
            {
                "ParsekRaceScenario.OnAwake", new Entry
                {
                    Ungated = "stock builds this module only from a race mark's proto; makes an empty list",
                    Invoke = v => { v.Module = new ParsekRaceScenario(); v.Module.OnAwake(); },
                }
            },
            {
                "ParsekRaceScenario.OnLoad", new Entry
                {
                    Ungated = "makes the gate's decision from the mark it is handed",
                    Invoke = v => v.Module.OnLoad(v.Mark),
                }
            },
            {
                "ParsekRaceScenario.OnSave", new Entry
                {
                    Ungated = "must write back a mark the gate refuses (a newer build's, a damaged one)",
                    Invoke = v =>
                    {
                        var saved = new ConfigNode("SCENARIO");
                        if (v.Mark != null)
                        {
                            saved.AddValue("name", v.Mark.GetValue("name"));
                            saved.AddValue("scene", v.Mark.GetValue("scene"));
                        }
                        v.Module.OnSave(saved);
                        Assert.Equal((v.Mark ?? new ConfigNode("SCENARIO")).ToString(), saved.ToString());
                    },
                }
            },
            {
                "ParsekRaceScenario.Start", new Entry
                {
                    Ungated = "adds the module's one handler; stock builds this module only from a race mark's proto",
                    Invoke = v => v.Module.Start(),
                }
            },
            {
                "ParsekRaceScenario.EndSync", new Entry
                {
                    Ungated = "ends the exchange of the attached session, whatever the gate says by then; none outside an active race",
                    Invoke = v => typeof(ParsekRaceScenario).GetMethod("EndSync", BindingFlags.Instance | BindingFlags.NonPublic)
                        .Invoke(v.Module, new object[] { GameScenes.MAINMENU }),
                }
            },
            {
                "ParsekRaceScenario.OnDestroy", new Entry
                {
                    Ungated = "drops the session its own load opened, whatever the gate says by then; none outside an active race",
                    Invoke = v => v.Module.OnDestroy(),
                }
            },
            {
                "ParsekTestCommandAddon.RaceCommandImpl", new Entry
                {
                    Ungated = "answers in every save, a single-player one too; reads the shared folder of an active race only",
                    Invoke = v =>
                    {
                        Assert.Null(RaceRuntime.Current);
                        Assert.EndsWith(" session=false", TestCommandRaceCommand.FormatLine(
                            TestCommandRaceCommand.BuildStatusPayload(RaceGate.HasRaceMark, RaceGate.IsRaceActive,
                                RaceGate.CurrentReason, RaceGate.CurrentLink, null, null, null)));
                    },
                }
            },
            {
                "ParsekTestCommandAddon.RaceSetupImpl", new Entry
                {
                    Ungated = "makes a race from whatever save is loaded, a single-player one too, and in a new save only",
                    // Its checks; everything it writes comes after the way to the main menu.
                    Invoke = v => Assert.Equal(1, RaceCreatePlanTests.Plan().Link.RaceLinkFormat),
                }
            },
            {
                "ParsekTestCommandAddon.PrepareRaceCreate", new Entry
                {
                    Ungated = "RaceSetupImpl's create half, reached through it only",
                    Invoke = v => Assert.Equal("Create", RaceCreatePlanTests.Plan().Action),
                }
            },
            {
                "ParsekTestCommandAddon.PrepareRaceJoin", new Entry
                {
                    Ungated = "RaceSetupImpl's join half, reached through it only",
                    Invoke = v => Assert.Equal("Join",
                        RaceJoinPlanTests.Plan(RaceJoinPlanTests.Request(), RaceJoinPlanTests.Shared()).Action),
                }
            },
            { "RaceSuitPickerSetupPatch.Postfix", new Entry { Invoke = v => WithoutAMark(v, () => RaceSuitPickerSetupPatch.Postfix(null, null)) } },
            { "RaceSuitPickerInitPatch.Prefix", new Entry { Invoke = v => WithoutAMark(v, () => Assert.True(RaceSuitPickerInitPatch.Prefix(null))) } },
            { "RaceSuitPickerChoicePatch.Prefix", new Entry { Invoke = v => WithoutAMark(v, () => Assert.True(RaceSuitPickerChoicePatch.Prefix("another suit", null))) } },
            { "RaceSuitPickerLabelPatch.Postfix", new Entry { Invoke = v => WithoutAMark(v, () => RaceSuitPickerLabelPatch.Postfix(null)) } },
            { "RaceVesselFocusSavedFilePatch.Prefix", new Entry { Invoke = v => WithoutAMark(v, () => { int index = 7; RaceVesselFocusSavedFilePatch.Prefix("persistent", ref index); Assert.Equal(7, index); }) } },
            { "RaceVesselFocusGamePatch.Prefix", new Entry { Invoke = v => WithoutAMark(v, () => { int index = 7; RaceVesselFocusGamePatch.Prefix(null, ref index); Assert.Equal(7, index); }) } },
            { "RaceVesselFocusLaunchSitePatch.Prefix", new Entry { Invoke = v => WithoutAMark(v, () => RaceVesselFocusLaunchSitePatch.Prefix(null, true)) } },
            {
                "RaceSitesWorld.TintNewBuilding", new Entry
                {
                    Ungated = "heard only while a race's space center stands away from the stock place, and does nothing without one",
                    Invoke = v => new RaceSitesWorld().TintNewBuilding(null, 0),
                }
            },
            {
                "RaceSuitDyePatch.Postfix", new Entry
                {
                    Ungated = "asks RaceLooks.Active, which is there while a session's looks are; the category RaceLooks sets one of its own in any save",
                    Invoke = v => { Assert.Null(RaceLooks.Active); RaceSuitDyePatch.Postfix(null, null, null, null); },
                }
            },
            { "RaceLooks.OnKerbalAdded", new Entry { Ungated = LooksOnlyInASession, Invoke = v => Assert.Null(RaceSession.Current) } },
            { "RaceLooks.OnKerbalTypeChange", new Entry { Ungated = LooksOnlyInASession, Invoke = v => Assert.Null(RaceSession.Current) } },
            { "UncountedPartsWarning.HandleFlightReady", new Entry { Ungated = OnlyInASession, Invoke = v => Assert.Null(RaceSession.Current) } },
            { "UncountedPartsWarning.HandleSituationChange", new Entry { Ungated = OnlyInASession, Invoke = v => Assert.Null(RaceSession.Current) } },
            { "UncountedPartsWarning.HandleVesselModified", new Entry { Ungated = OnlyInASession, Invoke = v => Assert.Null(RaceSession.Current) } },
            { "UncountedPartsWarning.HandlePartAttached", new Entry { Ungated = OnlyInASession, Invoke = v => Assert.Null(RaceSession.Current) } },
        };

        // Every switch a player turned on in his own game stays on, through a scene and with the debug menu open.
        private static void KeepsAPlayersCheats(Visit visit)
        {
            WithoutAMark(visit, () =>
            {
                List<System.Reflection.FieldInfo> switches = CheatOptionsWatch.Switches.Select(name => typeof(CheatOptions).GetField(name)).ToList();
                try
                {
                    switches.ForEach(f => f.SetValue(null, true));
                    RaceCheatAgencyPatch.Prefix();
                    Assert.Empty(ParsekRaceCheatHold.Sweep("test"));
                    Assert.All(switches, f => Assert.Equal(true, f.GetValue(null)));
                }
                finally
                {
                    switches.ForEach(f => f.SetValue(null, false));
                }
            });
        }

        // The held option goes by the mark, so a race save keeps it off while Parsek is off.
        private static void HoldsTheOptionByTheMark()
        {
            var difficulty = new GameParameters.DifficultyParams { AllowOtherLaunchSites = true };
            bool held = RaceGate.HasRaceMark && !RaceGate.CurrentLink.AlternateSites;
            Assert.Equal(held, ParsekRaceLaunchHold.Hold(difficulty, "test"));
            Assert.Equal(!held, difficulty.AllowOtherLaunchSites);
            // So do the nine: the race file is read in a race save only.
            var folder = new InMemoryRaceFolder();
            Assert.Null(ParsekRaceDifficultyHold.ReadRace(folder, "test"));
            Assert.Equal(RaceGate.HasRaceMark ? 1 : 0, folder.Reads.Count);
        }

        // The save lock in stock's order, one write and one read: a file without a mark, and its list file, stay as they are.
        private static void LocksNoSaveWithoutAMark(Visit visit)
        {
            ConfigNode root = new ConfigNode(), game = root.AddNode("GAME");
            game.AddValue("version", "1.12.5");
            if (visit.Mark != null)
                game.AddNode(visit.Mark);
            string before = root.ToString(), listed = "1.12.5";
            var running = (Game)System.Runtime.Serialization.FormatterServices.GetUninitializedObject(typeof(Game));
            RaceSaveLockScopePatch.Prefix(running, "persistent", Folder, out RaceSaveLockIo.Outer outer);
            RaceSaveLockGamePatch.Postfix(running, root);
            Assert.Equal(visit.Mark == null, before == root.ToString());
            RaceSaveListWritePatch.Prefix("persistent", Folder, ref listed, out string kept);
            Assert.Equal(visit.Mark == null, listed == "1.12.5");
            RaceSaveListWritePatch.Finalizer(ref listed, kept);
            RaceSaveLockScopePatch.Finalizer(outer);
            RaceSaveUnlockFilePatch.Postfix("persistent", Folder, root);
            RaceSaveUnlockGamePatch.Prefix(root, "persistent");
            Assert.Equal(before, root.ToString());

            var revert = (GameBackup)System.Runtime.Serialization.FormatterServices.GetUninitializedObject(typeof(GameBackup));
            typeof(GameBackup).GetProperty("Config").GetSetMethod(true).Invoke(revert, new object[] { root });
            RaceSaveLockBackupPatch.Prefix(revert, "persistent", Folder, out ConfigNode locked);
            Assert.Equal(visit.Mark == null, locked == null);
            RaceSaveLockBackupPatch.Finalizer(locked);
            Assert.Equal(before, root.ToString());

            bool compatible = true;
            long time = 5;
            RaceSaveListReadPatch.Postfix(ref listed, ref compatible, ref time);
            Assert.Equal("1.12.5 True 5", listed + " " + compatible + " " + time);
        }

        private static object RunPatch(Type patch, string method, params object[] arguments)
        {
            return patch.GetMethod(method, BindingFlags.Static | BindingFlags.NonPublic).Invoke(null, arguments);
        }

        /// <summary>A patch that reads the gate first never looks at the null window it is handed.</summary>
        private static void WithoutAMark(Visit visit, Action patch)
        {
            if (visit.Mark == null)
                patch();
        }

        private static void InvokeAll(Visit visit)
        {
            foreach (Entry entry in Entries.Values)
                entry.Invoke?.Invoke(visit);
        }

        // ------------------------------------------------------------------ the save and the files

        private string NewSaveRoot()
        {
            string dir = Path.Combine(Path.GetTempPath(), "parsek-sp-inert-" + Guid.NewGuid().ToString("N"));
            tempDirs.Add(dir);
            return Path.Combine(dir, "save");
        }

        [Fact]
        public void ASinglePlayerSave_IsByteIdenticalAroundEveryRaceEntryPoint()
        {
            string root = NewSaveRoot();
            bool ran = false;
            (string first, string second) = SaveWriterDriver.Run(_ =>
            {
                InvokeAll(new Visit());
                Assert.False(RaceGate.HasRaceMark);
                Assert.False(RaceGate.IsRaceActive);
                ran = true;
            }, root);
            Assert.True(ran);
            Assert.Contains("name = ParsekScenario", first);
            Assert.Contains("  Parsek/GameState/ledger.pgld\n", first);
            Assert.True(first == second, "the single-player save changed around the race entry points");
            Assert.DoesNotContain(RaceFormat.ScenarioModuleName, second);
            Assert.False(Directory.Exists(Path.Combine(root, "Parsek", "Race")));
        }

        [Fact]
        public void TheComparison_SeesARaceFile()
        {
            string root = NewSaveRoot();
            (string first, string second) = SaveWriterDriver.Run(_ => WriteFile(root, "Parsek/Race/local.cfg", "x"), root);
            Assert.NotEqual(first, second);
            Assert.Contains("  Parsek/Race/local.cfg\n", second);
        }

        [Theory]
        [InlineData("OffTimeline")]
        [InlineData("LoadFault")]
        [InlineData("BackupFailed")]
        [InlineData("BackupFolder")]
        public void ARaceSaveParsekIsOffIn_KeepsItsRaceFilesAndItsMark(string state)
        {
            string root = NewSaveRoot();
            string shared = Path.Combine(Path.GetDirectoryName(root), "shared");
            WriteFile(shared, "race.cfg", "raceId = a");
            WriteFile(shared, "players/p_a/standing.cfg", "seq = 4");
            string raceDir = Path.Combine(root, "Parsek", "Race");
            bool ran = false;
            (string first, string second) = SaveWriterDriver.Run(_ =>
            {
                WriteFile(raceDir, "local.cfg", "folder = shared");
                WriteFile(raceDir, "own/standing.cfg", "seq = 4");
                string before = SaveWriterDriver.SaveFolderText(raceDir) + SaveWriterDriver.SaveFolderText(shared);
                if (state == "OffTimeline")
                    OffTimelineMode.Enter(Folder, "back", 1.0, "test");
                else
                    PreParsekBackup.ArmHold(Folder, "test",
                        (PreParsekBackup.HoldKind)Enum.Parse(typeof(PreParsekBackup.HoldKind), state));

                ConfigNode mark = RaceLinkCodecTests.BuildLinkNode();
                mark.AddNode("FUTURE_CHILD").AddValue("a", "1");
                InvokeAll(new Visit { Mark = mark });

                Assert.True(RaceGate.HasRaceMark);
                Assert.False(RaceGate.IsRaceActive);
                Assert.Equal(before, SaveWriterDriver.SaveFolderText(raceDir) + SaveWriterDriver.SaveFolderText(shared));
                // The save writers are compared next: they run with Parsek on, as they did before.
                OffTimelineMode.Clear("test");
                PreParsekBackup.ClearHold("test");
                Directory.Delete(raceDir, true);
                ran = true;
            }, root);
            Assert.True(ran);
            Assert.True(first == second, "the save changed around the race entry points while Parsek was off");
        }

        private static void WriteFile(string root, string rel, string text)
        {
            string path = Path.Combine(root, rel);
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(path, text);
        }

        // ------------------------------------------------------------------ the source gate

        [Fact]
        public void EveryRaceEntryPoint_ReadsTheGateFirst_OrSaysWhyNot()
        {
            List<SourceEntry> derived = DeriveEntries(RaceEntrySources());
            Assert.True(derived.Count >= 9, "only " + derived.Count + " race entry points were derived; the parse broke");
            List<string> problems = EntryProblems(derived, Entries.ToDictionary(e => e.Key, e => e.Value.Ungated));
            Assert.True(problems.Count == 0,
                "A race entry point reads RaceGate.HasRaceMark or RaceGate.IsRaceActive in its first statement, or its "
                + "row in SinglePlayerInertnessTests.Entries says why it cannot; the table names exactly the derived "
                + "entries:\n" + string.Join("\n", problems));
            // Nothing in the table is skipped without saying that it only subscribes.
            Assert.All(Entries.Where(e => e.Value.Invoke == null),
                e => Assert.StartsWith(Subscribes, e.Value.Ungated ?? "(no reason) " + e.Key));
        }

        private sealed class SourceEntry
        {
            public string File;
            public string Name;
            public bool Gated;
        }

        /// <summary>The race files, and the race's patches and seam verbs, which live with the
        /// other patches and verbs.</summary>
        private static List<KeyValuePair<string, string>> RaceEntrySources()
        {
            string repoRoot = Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", ".."));
            List<KeyValuePair<string, string>> files = GrepAuditTests.RaceSourceScan(repoRoot).Files
                .Select(f => new KeyValuePair<string, string>(f.Rel, f.MaskedText)).ToList();
            foreach (string pattern in new[] { "Patches/Race*.cs", "TestCommands/ParsekTestCommandAddon.Race*.cs" })
            {
                string dir = Path.Combine(repoRoot, "Source", "Parsek", Path.GetDirectoryName(pattern));
                foreach (string path in Directory.GetFiles(dir, Path.GetFileName(pattern)))
                    files.Add(new KeyValuePair<string, string>("Source/Parsek/" + Path.GetDirectoryName(pattern) + "/"
                        + Path.GetFileName(path), Mask(SourceTextCache.ReadAllText(path))));
            }
            return files;
        }

        private static string Mask(string source)
        {
            return GrepAuditTests.RaceLexFile("x.cs", "", source).MaskedText;
        }

        private static readonly Regex TypeDecl = new Regex(@"\b(?:class|struct)\s+(\w+)([^{};]*)\{", RegexOptions.CultureInvariant);
        private static readonly Regex MethodDecl = new Regex(
            @"(?<mods>(?:\b(?:public|private|internal|protected|static|override|virtual|sealed|async|unsafe)\s+)*)"
            + @"[\w<>\[\],.?]+\s+(?<name>\w+)\s*\((?<args>(?>[^()]+|\([^()]*\))*)\)\s*(?:\{|=>)", RegexOptions.CultureInvariant);
        private static readonly Regex GameEventAdd = new Regex(
            @"\bGameEvents(?:\s*\.\s*\w+)+?\s*\.\s*Add\s*\(\s*(?:this\s*\.\s*)?(?<handler>[^)]*)\)", RegexOptions.CultureInvariant);
        private static readonly Regex GateRead = new Regex(
            @"\bRaceGate\s*\.\s*(?:HasRaceMark|IsRaceActive)\b", RegexOptions.CultureInvariant);

        private static readonly Regex PatchMethodAttribute = new Regex(
            @"\bHarmony(?:Prefix|Postfix|Finalizer|Transpiler)\b", RegexOptions.CultureInvariant);

        private static readonly HashSet<string> Modifiers = new HashSet<string>(StringComparer.Ordinal)
        {
            "public", "private", "internal", "protected", "static", "sealed", "abstract", "partial", "readonly",
            "override", "virtual", "async", "unsafe", "extern", "new",
        };

        private static readonly HashSet<string> UnityMessages = new HashSet<string>(StringComparer.Ordinal)
        {
            "Awake", "Start", "OnEnable", "OnDisable", "OnDestroy", "Update", "LateUpdate", "FixedUpdate", "OnGUI",
            "OnApplicationQuit", "OnApplicationFocus", "OnApplicationPause",
        };

        /// <summary>
        /// The entry points of masked race sources: the callbacks of a Unity or KSP host type, the
        /// handlers a file adds to <c>GameEvents</c> (one that is not a method group is listed as
        /// <c>(unreadable handler)</c>), the methods Harmony runs, named by convention in a patch
        /// class or by <c>[HarmonyPrefix]</c> and its siblings, and the bodies of the seam verbs.
        /// </summary>
        private static List<SourceEntry> DeriveEntries(IEnumerable<KeyValuePair<string, string>> files)
        {
            var found = new List<SourceEntry>();
            foreach (KeyValuePair<string, string> file in files)
            {
                string text = file.Value;
                var types = TypeDecl.Matches(text).Cast<Match>().Select(m => new
                {
                    Name = m.Groups[1].Value,
                    Bases = m.Groups[2].Value,
                    Attributes = AttributesBefore(text, m.Index),
                    Start = m.Index + m.Length,
                    End = MatchingBrace(text, m.Index + m.Length - 1),
                }).ToList();
                List<string> handlers = GameEventAdd.Matches(text).Cast<Match>()
                    .Select(m => m.Groups["handler"].Value.Trim()).ToList();
                foreach (string handler in handlers.Where(h => !Regex.IsMatch(h, @"^\w+$")))
                    found.Add(new SourceEntry { File = file.Key, Name = "(unreadable handler) " + handler });
                foreach (Match m in MethodDecl.Matches(text))
                {
                    var type = types.Where(t => t.Start <= m.Index && m.Index < t.End).OrderBy(t => t.Start).LastOrDefault();
                    if (type == null)
                        continue;
                    string name = m.Groups["name"].Value;
                    bool host = Regex.IsMatch(type.Bases, @"\b(?:MonoBehaviour|ScenarioModule|VesselModule|PartModule)\b")
                        || Regex.IsMatch(type.Attributes, @"\bKSP(?:Addon|Scenario)\b");
                    bool isOverride = m.Groups["mods"].Value.Contains("override");
                    bool patch = PatchMethodAttribute.IsMatch(AttributesBefore(text, m.Index))
                        || (Regex.IsMatch(type.Attributes, @"\bHarmonyPatch\b")
                            && Regex.IsMatch(name, @"^(?:Prefix|Postfix|Finalizer|Transpiler)$"));
                    bool verb = type.Name == "ParsekTestCommandAddon" && Regex.IsMatch(m.Groups["args"].Value, @"^\s*ParsedCommand\s");
                    if (!(host && (UnityMessages.Contains(name) || isOverride)) && !handlers.Contains(name) && !patch && !verb)
                        continue;
                    int bodyEnd = text.IndexOf(';', m.Index + m.Length);
                    string firstStatement = bodyEnd < 0 ? "" : text.Substring(m.Index + m.Length, bodyEnd - m.Index - m.Length);
                    found.Add(new SourceEntry
                    {
                        File = file.Key, Name = type.Name + "." + name, Gated = GateRead.IsMatch(firstStatement),
                    });
                }
            }
            return found;
        }

        /// <summary>
        /// The attribute lists in front of the declaration at <paramref name="declaration"/>, read
        /// backwards over its modifiers, each list to its own opening bracket: a list may hold
        /// brackets and braces (<c>new[] { typeof(bool) }</c>), so neither ends it.
        /// </summary>
        private static string AttributesBefore(string text, int declaration)
        {
            int start = declaration;
            while (true)
            {
                int i = start - 1;
                while (i >= 0 && char.IsWhiteSpace(text[i])) i--;
                if (i < 0)
                    break;
                int at = i;
                if (text[i] == ']')
                {
                    int depth = 0;
                    for (; at >= 0; at--)
                    {
                        if (text[at] == ']') depth++;
                        else if (text[at] == '[' && --depth == 0) break;
                    }
                    if (at < 0)
                        break;
                }
                else
                {
                    while (at >= 0 && char.IsLetter(text[at])) at--;
                    at++;
                    if (!Modifiers.Contains(text.Substring(at, i + 1 - at)))
                        break;
                }
                start = at;
            }
            return text.Substring(start, declaration - start);
        }

        private static int MatchingBrace(string text, int open)
        {
            int depth = 0;
            for (int i = open; i < text.Length; i++)
            {
                if (text[i] == '{') depth++;
                else if (text[i] == '}' && --depth == 0) return i;
            }
            return text.Length;
        }

        /// <summary>The differences between the derived entries and the table (name -> reason not to
        /// read the gate, null when the entry reads it).</summary>
        private static List<string> EntryProblems(List<SourceEntry> derived, Dictionary<string, string> table)
        {
            var problems = new List<string>();
            foreach (SourceEntry e in derived)
            {
                string reason;
                if (!table.TryGetValue(e.Name, out reason))
                    problems.Add("[unlisted] " + e.File + ": " + e.Name);
                else if (!e.Gated && string.IsNullOrWhiteSpace(reason))
                    problems.Add("[no-gate] " + e.File + ": " + e.Name);
                else if (e.Gated && reason != null)
                    problems.Add("[stale-reason] " + e.File + ": " + e.Name);
            }
            problems.AddRange(table.Keys.Where(k => derived.All(e => e.Name != k)).Select(k => "[stale] " + k));
            problems.Sort(StringComparer.Ordinal);
            return problems;
        }

        [Fact]
        public void PlantedEntries_AreDerived_AndAnUngatedOneIsRed()
        {
            const string source = @"
namespace Parsek
{
    [KSPAddon(KSPAddon.Startup.Flight, false)]
    public sealed class PlantedHost : MonoBehaviour
    {
        public void Awake() { if (!RaceGate.HasRaceMark) return; GameEvents.onVesselChange.Add(HandleChange); }
        private void Update() { Draw(); if (!RaceGate.IsRaceActive) return; }
        private void HandleChange(Vessel v) { Draw(); }
        private void Draw() { /* RaceGate.IsRaceActive */ }
        internal struct Row { public override string ToString() { return null; } }
    }
    [HarmonyPatch(typeof(FlightDriver), ""Start"")]
    internal static class PlantedPatch
    {
        private static bool Prefix(ref bool __result) => !RaceGate.HasRaceMark || Decide(__result);
        private static void Postfix() { string s = ""RaceGate.HasRaceMark""; }
        private static bool Decide(bool x) { return x; }
    }
    internal static class Pure { internal static void Update() { } }
    public partial class ParsekTestCommandAddon
    {
        private void RaceSetupImpl(ParsedCommand cmd) { Run(); }
        private void Lambda() { GameEvents.onGamePause.Add(() => Run()); }
    }
}";
            List<SourceEntry> derived = DeriveEntries(new[] { new KeyValuePair<string, string>("P.cs", Mask(source)) });
            Assert.Equal(new[]
            {
                "(unreadable handler) (", "ParsekTestCommandAddon.RaceSetupImpl", "PlantedHost.Awake",
                "PlantedHost.HandleChange", "PlantedHost.Update", "PlantedPatch.Postfix", "PlantedPatch.Prefix",
            }, derived.Select(e => e.Name).OrderBy(n => n, StringComparer.Ordinal).ToArray());
            Assert.Equal(new[] { "PlantedHost.Awake", "PlantedPatch.Prefix" },
                derived.Where(e => e.Gated).Select(e => e.Name).OrderBy(n => n, StringComparer.Ordinal).ToArray());

            Assert.Equal(new[]
            {
                "[no-gate] P.cs: PlantedHost.HandleChange",
                "[no-gate] P.cs: PlantedPatch.Postfix",
                "[stale-reason] P.cs: PlantedPatch.Prefix",
                "[stale] Gone.Update",
                "[unlisted] P.cs: (unreadable handler) (",
                "[unlisted] P.cs: PlantedHost.Update",
            }, EntryProblems(derived, new Dictionary<string, string>
            {
                { "PlantedHost.Awake", null },
                { "PlantedHost.HandleChange", null },
                { "PlantedPatch.Prefix", "a reason it no longer needs" },
                { "PlantedPatch.Postfix", " " },
                { "ParsekTestCommandAddon.RaceSetupImpl", "runs at the main menu" },
                { "Gone.Update", "gone" },
            }).ToArray());
        }

        [Theory]
        // The argument-type array puts braces and brackets inside the class's attribute.
        [InlineData("[HarmonyPatch(typeof(X), \"Y\", new[] { typeof(bool) })] internal static class P",
            "static bool Prefix(bool a)", "Prefix")]
        [InlineData("[HarmonyPatch(typeof(X), \"Y\", new Type[]\n{ typeof(bool), typeof(int[]) })]\n[HarmonyPriority(1)]\ninternal static class P",
            "static void Postfix()", "Postfix")]
        [InlineData("[KSPAddon(KSPAddon.Startup.Flight, false), Row(new[] { 1 })] public sealed class P", "void Update()", "Update")]
        // Harmony takes the method by its attribute, whatever its name.
        [InlineData("[HarmonyPatch(typeof(X), \"Y\")] static class P", "[HarmonyPrefix] private static bool Block()", "Block")]
        [InlineData("static class P", "[HarmonyPatch(typeof(X), \"Y\", new[] { typeof(bool) })]\n[HarmonyPostfix]\ninternal static void After()", "After")]
        // A parameter may carry an attribute of its own.
        [InlineData("[HarmonyPatch(typeof(X), \"Y\")] static class P", "static bool Prefix(X __instance, [HarmonyArgument(1)] int b)", "Prefix")]
        [InlineData("[HarmonyPatch(typeof(X), \"Y\", new[] { typeof(bool) })] static class P", "static bool Decide()", null)]
        // An attribute belongs to the declaration behind it, not to the next one.
        [InlineData("[HarmonyPatch(typeof(X), \"Y\")] static class Q { [HarmonyPrefix] static bool Q1() { return true; } } static class P",
            "static bool Prefix()", null)]
        public void PatchesAndHosts_AreDerivedThroughTheirAttributes(string type, string method, string expected)
        {
            string source = "namespace Parsek\n{\n" + type + "\n{\nprivate int before;\n" + method + " { return; }\n}\n}";
            IEnumerable<string> names = DeriveEntries(new[] { new KeyValuePair<string, string>("P.cs", Mask(source)) })
                .Select(e => e.Name).Where(n => n.StartsWith("P.", StringComparison.Ordinal));
            Assert.Equal(expected == null ? new string[0] : new[] { "P." + expected }, names.ToArray());
        }

        [Fact]
        public void EveryPatchClassOfTheMod_GivesAnEntry()
        {
            // The mod's own patches are the corpus of the forms a race patch may take.
            string dir = Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,
                "..", "..", "..", "..", "..", "Source", "Parsek", "Patches"));
            int withTypeArray = 0;
            var missed = new List<string>();
            foreach (string path in Directory.GetFiles(dir, "*.cs"))
            {
                string text = Mask(SourceTextCache.ReadAllText(path));
                List<SourceEntry> derived = DeriveEntries(new[] { new KeyValuePair<string, string>(path, text) });
                foreach (Match m in TypeDecl.Matches(text))
                {
                    string attributes = AttributesBefore(text, m.Index);
                    if (!Regex.IsMatch(attributes, @"\bHarmonyPatch\b"))
                        continue;
                    if (attributes.Contains("{"))
                        withTypeArray++;
                    if (!derived.Any(e => e.Name.StartsWith(m.Groups[1].Value + ".", StringComparison.Ordinal)))
                        missed.Add(Path.GetFileName(path) + ": " + m.Groups[1].Value);
                }
            }
            Assert.True(missed.Count == 0, "no entry derived from:\n" + string.Join("\n", missed));
            Assert.True(withTypeArray >= 5, "only " + withTypeArray + " patch classes name their argument types");
        }

        // ------------------------------------------------------------------ the log, and the lane that reads it

        /// <summary>What a race-free session writes: RACE-20's route, pad, Space Center, Tracking Station.</summary>
        private string SinglePlayerSessionLog()
        {
            logLines.Clear();
            var visit = new Visit();
            foreach (GameScenes scene in new[] { GameScenes.FLIGHT, GameScenes.SPACECENTER, GameScenes.TRACKSTATION })
            {
                visit.Request(scene);
                visit.Loaded(scene);
            }
            return string.Join("\n", logLines);
        }

        [Fact]
        public void ASinglePlayerSession_LogsTheOneInertLinePerScene()
        {
            string log = SinglePlayerSessionLog();
            Assert.Equal(new[] { "FLIGHT", "SPACECENTER", "TRACKSTATION" }.Select(s =>
                "[Parsek][INFO][Race] Gate: not a race save reason=no-mark scene=" + s + " mark=False active=False"),
                log.Split('\n'));
        }

        [Fact]
        public void LaneRace20_ItsPatternsReadTheLinesTheGameWrites()
        {
            string spec = File.ReadAllText(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", "..",
                "harness", "scenarios", "RACE-20-single-player-hosts.toml"));
            string[] required = Patterns(spec, "required").Where(p => p.Contains("[Race")).ToArray();
            string[] forbidden = Patterns(spec, "forbidden");
            Assert.Equal(4, required.Length);

            string log = SinglePlayerSessionLog();
            Assert.All(required, p => Assert.Matches(p, log));
            Assert.All(forbidden, p => Assert.DoesNotMatch(p, log));
            // Each scene's line is needed.
            foreach (string line in log.Split('\n'))
                Assert.Contains(required, p => !Regex.IsMatch(log.Replace(line, ""), p));

            // The host's own lines for a race save, for one Parsek is off in and for a damaged mark.
            foreach (string mark in new[] { "race", "inert", "damaged" })
            {
                logLines.Clear();
                var visit = new Visit { Mark = RaceLinkCodecTests.BuildLinkNode(mark == "damaged" ? "x" : "1") };
                ParsekRaceBoot.GameFacts facts = visit.Facts();
                facts.ParsekInert = mark == "inert";
                visit.Boot.DecideAtRequest(GameScenes.FLIGHT, facts);
                Assert.NotEmpty(logLines);
                Assert.All(logLines, l => Assert.Contains(forbidden, p => Regex.IsMatch(l, p)));
                RaceGate.Clear(out _);
            }
            // And any line under any race log tag.
            foreach (string tag in GrepAuditTests.RaceLogTags)
            {
                logLines.Clear();
                ParsekLog.Verbose(tag, "anything");
                ParsekLog.Warn(tag, "anything");
                Assert.All(logLines, l => Assert.Contains(forbidden, p => Regex.IsMatch(l, p)));
            }
        }

        /// <summary>The strings of one <c>[expectations.logContracts]</c> list.</summary>
        internal static string[] Patterns(string spec, string key)
        {
            Match list = Regex.Match(spec, @"^" + key + @" = \[\r?\n(.*?)^\]", RegexOptions.Multiline | RegexOptions.Singleline);
            Assert.True(list.Success, "no " + key + " list in the lane");
            return Regex.Matches(list.Groups[1].Value, "^\\s*\"(.*)\",\\s*$", RegexOptions.Multiline).Cast<Match>()
                .Select(m => m.Groups[1].Value.Replace("\\\\", "\\").Replace("\\\"", "\"")).ToArray();
        }
    }
}
