using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// A pre-Parsek backup folder keeps Parsek off (owner ruling 2026-12-18): the real OnLoad of
    /// a save whose folder holds the backup sentinel goes inert, posts one notice, writes no
    /// Parsek folder, and the real OnSave writes the loaded node back verbatim. A scene change
    /// keeps the hold silently; a load from the main menu checks the sentinel again. A backup
    /// folder whose save already holds Parsek data loads normally.
    /// </summary>
    public partial class ParsekScenarioOnLoadStepOrderTests
    {
        private const string BackupFolderNoticeRow = "seam ParsekHarmony.QueueNoticeForSettledScene";

        // catches: a backup folder that loads Parsek (stores, a format stamp, a Parsek/ folder),
        // a notice per scene change instead of per load, or a deleted sentinel that still holds.
        [Fact]
        public void ABackupFolder_LoadsInert_WithOneNotice_AndAMainMenuLoadChecksTheSentinelAgain()
        {
            using (var fixture = new BackupFolderFixture(this))
            {
                fixture.WriteSentinel("Jeb's Career");
                ConfigNode loaded = fixture.NewSaveTarget();
                string loadedText = loaded.ToString();

                // The load from the main menu: held, one notice naming the source save.
                BackupFolderRun first = fixture.Load(loaded.CreateCopy(), fromMainMenu: true);
                Assert.True(PreParsekBackup.IsHoldActiveFor(fixture.SaveFolder));
                Assert.Equal(PreParsekBackup.HoldKind.BackupFolder, PreParsekBackup.HeldKind);
                Assert.Equal(1, first.Steps.Count(r => r == BackupFolderNoticeRow));
                Assert.Equal(new[]
                {
                    "This is the pre-Parsek backup of Jeb's Career. Parsek stays off in it so it stays as it was.",
                }, fixture.Notices);
                Assert.Contains(logLines, l => l.Contains("[INFO][Backup]")
                    && l.Contains("Backup-folder hold armed: save='" + fixture.SaveFolder + "' reason=pre-parsek-backup-folder"));
                Assert.Contains(logLines, l => l.Contains("[Scenario]")
                    && l.Contains("OnLoad: pre-Parsek backup folder - Parsek node kept verbatim"));
                Assert.DoesNotContain(logLines, l => l.Contains("OnLoad: every save-scoped store loaded"));
                Assert.DoesNotContain(logLines, l => l.Contains("[WARN][Backup]"));
                Assert.Equal(loadedText, first.Written.ToString());
                Assert.Contains(logLines, l => l.Contains("[Scenario]")
                    && l.Contains("OnSave: pre-Parsek backup folder - wrote the loaded Parsek node back verbatim"));
                Assert.False(Directory.Exists(Path.Combine(fixture.SaveRoot, "Parsek")),
                    "a backup folder must not gain a Parsek folder");

                // The next scene's load of the same save: still held, no second notice.
                BackupFolderRun next = fixture.Load(first.Written.CreateCopy(), fromMainMenu: false);
                Assert.True(PreParsekBackup.IsHoldActiveFor(fixture.SaveFolder));
                Assert.DoesNotContain(BackupFolderNoticeRow, next.Steps);
                Assert.Single(fixture.Notices);
                Assert.Equal(loadedText, next.Written.ToString());

                // A load from the main menu clears the hold and arms it again: one more notice.
                BackupFolderRun again = fixture.Load(next.Written.CreateCopy(), fromMainMenu: true);
                Assert.True(PreParsekBackup.IsHoldActiveFor(fixture.SaveFolder));
                Assert.Equal(1, again.Steps.Count(r => r == BackupFolderNoticeRow));
                Assert.Equal(2, fixture.Notices.Count);
                Assert.Contains(logLines, l => l.Contains("Backup-folder hold cleared: save='" + fixture.SaveFolder
                    + "' reason=fresh load from the main menu: checking the backup folder again"));
                Assert.False(Directory.Exists(Path.Combine(fixture.SaveRoot, "Parsek")));

                // The player deletes the sentinel: the next load from the main menu runs Parsek.
                File.Delete(Path.Combine(fixture.SaveRoot, PreParsekBackup.SentinelName));
                BackupFolderRun freed = fixture.Load(PopulatedSaveNode(), fromMainMenu: true);
                Assert.False(PreParsekBackup.IsAnyHoldArmed);
                Assert.DoesNotContain(BackupFolderNoticeRow, freed.Steps);
                Assert.Equal(2, fixture.Notices.Count);
                Assert.Contains(logLines, l => l.Contains("OnLoad: every save-scoped store loaded (cold)"));
            }
        }

        // catches: a sentinel check that reads a folder name, so a live career named like a
        // backup is switched off.
        [Fact]
        public void ASaveWithoutTheSentinel_LoadsAsUsual()
        {
            using (var fixture = new BackupFolderFixture(this))
            {
                BackupFolderRun run = fixture.Load(PopulatedSaveNode(), fromMainMenu: true);
                Assert.False(PreParsekBackup.IsAnyHoldArmed);
                Assert.DoesNotContain(BackupFolderNoticeRow, run.Steps);
                Assert.Empty(fixture.Notices);
                Assert.Contains(logLines, l => l.Contains("OnLoad: every save-scoped store loaded (cold)"));
            }
        }

        // catches: a sentinel-only hold that switches Parsek off in a backup folder whose save
        // already holds Parsek data (the player played Parsek there, or copied a Parsek save in).
        [Fact]
        public void ABackupFolder_WhoseSaveHoldsParsekData_LoadsNormally_WithOneInfoLine()
        {
            using (var fixture = new BackupFolderFixture(this))
            {
                fixture.WriteSentinel("Jeb's Career");
                BackupFolderRun run = fixture.Load(PopulatedSaveNode(), fromMainMenu: true);
                Assert.False(PreParsekBackup.IsAnyHoldArmed);
                Assert.DoesNotContain(BackupFolderNoticeRow, run.Steps);
                Assert.Empty(fixture.Notices);
                Assert.Single(logLines, l => l.Contains("[INFO][Backup]")
                    && l.Contains("Backup folder loads normally: save='" + fixture.SaveFolder + "'")
                    && l.Contains("already holds Parsek data"));
                Assert.DoesNotContain(logLines, l => l.Contains("Backup-folder hold armed"));
                Assert.Contains(logLines, l => l.Contains("OnLoad: every save-scoped store loaded (cold)"));
            }
        }

        private sealed class BackupFolderRun
        {
            internal List<string> Steps;
            internal ConfigNode Written;
        }

        /// <summary>Owns the save folder, the gate overrides and the notice seam for one fact.</summary>
        private sealed class BackupFolderFixture : IDisposable
        {
            private readonly ParsekScenarioOnLoadStepOrderTests owner;
            private readonly HighLogic priorHighLogic;
            private readonly object priorLastSaveFolder;
            internal readonly string SaveRoot;
            internal readonly string SaveFolder;
            internal static List<string> NoticeSink;
            internal readonly List<string> Notices = new List<string>();

            internal BackupFolderFixture(ParsekScenarioOnLoadStepOrderTests owner)
            {
                this.owner = owner;
                // HighLogic.SaveFolder reads and writes HighLogic.fetch, which is null headless.
                priorHighLogic = HighLogic.fetch;
                HighLogic.fetch = BackgroundRecorderCharacterizationSupport.Alive<HighLogic>();
                priorLastSaveFolder = StaticField("lastSaveFolder").GetValue(null);
                SaveFolder = "parsek-bkfolder-" + Guid.NewGuid().ToString("N");
                SaveRoot = Path.Combine(Path.GetTempPath(), SaveFolder);
                Directory.CreateDirectory(SaveRoot);
                HighLogic.SaveFolder = SaveFolder;
                RecordingPaths.SaveRootOverrideForTesting = SaveRoot;
                ParsekGameModeGate.ResetForTesting();
                ParsekGameModeGate.ModeOverrideForTesting = Game.Modes.CAREER;
                ParsekGameModeGate.SceneOverrideForTesting = GameScenes.SPACECENTER;
                NoticeSink = Notices;
                // QueueNoticeForSettledScene starts a Unity coroutine: swapped where the hold posts it.
                owner.harmony.Patch(
                    AccessTools.Method(typeof(ParsekScenario), "TryEnterBackupFolderHold"),
                    transpiler: new HarmonyMethod(typeof(BackupFolderFixture), nameof(TranspileNotice)));
            }

            public static IEnumerable<CodeInstruction> TranspileNotice(IEnumerable<CodeInstruction> instructions)
            {
                MethodInfo notice = AccessTools.Method(typeof(ParsekHarmony), nameof(ParsekHarmony.QueueNoticeForSettledScene));
                foreach (CodeInstruction instruction in instructions)
                {
                    if ((instruction.opcode == System.Reflection.Emit.OpCodes.Call
                            || instruction.opcode == System.Reflection.Emit.OpCodes.Callvirt)
                        && Equals(instruction.operand, notice))
                        instruction.operand = AccessTools.Method(typeof(BackupFolderFixture), nameof(NoticeSeam));
                    yield return instruction;
                }
            }

            public static void NoticeSeam(string notice)
            {
                StepRecorder.QueueNoticeSeam(notice);
                NoticeSink?.Add(notice);
            }

            /// <summary>The sentinel the backup writer puts in every backup folder (CRLF lines).</summary>
            internal void WriteSentinel(string sourceSave)
            {
                File.WriteAllText(Path.Combine(SaveRoot, PreParsekBackup.SentinelName),
                    "This folder is a Parsek pre-installation backup of your save.\r\n"
                    + "Source save: " + sourceSave + "\r\n"
                    + "Created: 2026-12-18 12:00\r\n");
            }

            internal ConfigNode NewSaveTarget()
            {
                // What stock's ScenarioModule.Save writes before OnSave (and all a backup holds).
                var target = new ConfigNode("SCENARIO");
                target.AddValue("name", "ParsekScenario");
                target.AddValue("scene", "7, 8, 5, 6");
                return target;
            }

            internal BackupFolderRun Load(ConfigNode saveNode, bool fromMainMenu)
            {
                if (fromMainMenu)
                {
                    ResetStatics();
                    StaticField("initialLoadDone").SetValue(null, false);
                    StaticField("lastSaveFolder").SetValue(null, null);
                }
                InstallPlanetarium(100.0);
                HighLogic.CurrentGame = null;
                FlightDriver.StartupBehaviour = FlightDriver.StartupBehaviours.RESUME_SAVED_FILE;
                HighLogic.LoadedScene = GameScenes.SPACECENTER;
                StaticField("lastOnSaveScene").SetValue(null, GameScenes.SPACECENTER);

                var instance = new ParsekScenario();
                ParsekScenario.SetInstanceForTesting(instance);
                owner.logLines.Clear();
                var run = new BackupFolderRun { Steps = new List<string>() };
                StepRecorder.Steps = run.Steps;
                try
                {
                    instance.OnLoad(saveNode);
                }
                finally
                {
                    StepRecorder.Steps = null;
                }
                try
                {
                    run.Written = NewSaveTarget();
                    instance.OnSave(run.Written);
                }
                finally
                {
                    instance.OnDestroy();
                }
                return run;
            }

            public void Dispose()
            {
                NoticeSink = null;
                ParsekGameModeGate.ResetForTesting();
                RecordingPaths.SaveRootOverrideForTesting = null;
                HighLogic.fetch = priorHighLogic;
                StaticField("lastSaveFolder").SetValue(null, priorLastSaveFolder);
                StaticField("initialLoadDone").SetValue(null, false);
                ResetStatics();
                try { Directory.Delete(SaveRoot, true); } catch { }
            }
        }
    }
}
