using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using HarmonyLib;
using Parsek.Patches;
using Xunit;

namespace Parsek.Tests.Race
{
    /// <summary>
    /// The lock of a multiplayer save (multiplayer R7-11): its rules over save files, and the patches' bodies in
    /// the order stock runs them. What stock itself makes of a locked file needs the game: lane RACE-42.
    /// </summary>
    [Collection("Sequential")]
    public class RaceSaveLockTests : IDisposable
    {
        private readonly List<string> log = new List<string>();

        public RaceSaveLockTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = log.Add;
            RaceSaveLockIo.Writes = true;
            RaceSaveLockIo.ReadsForTesting = true;
        }

        public void Dispose()
        {
            RaceSaveLockIo.Writes = true;
            RaceSaveLockIo.ReadsForTesting = true;
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        /// <summary>A save file as stock writes it, without or with the race mark.</summary>
        internal static ConfigNode Save(ConfigNode mark, string version = "1.12.5")
        {
            var root = new ConfigNode();
            ConfigNode game = root.AddNode("GAME");
            game.AddValue("version", version);
            game.AddValue("Title", "Mun or Bust (CAREER)");
            game.AddValue("Mode", "CAREER");
            game.AddValue("versionFull", "1.12.5.3190 (WindowsPlayer x64)");
            game.AddValue("versionCreated", "1.12.4.3187 (WindowsPlayer x64)");
            game.AddNode("PARAMETERS").AddValue("preset", "Normal");
            game.AddNode("SCENARIO").AddValue("name", "ParsekScenario");
            if (mark != null)
                game.AddNode(mark);
            game.AddNode("FLIGHTSTATE").AddValue("version", "1.12.5");
            return root;
        }

        internal static ConfigNode Mark() => RaceLinkCodecTests.BuildLinkNode();

        private static string Version(ConfigNode root) => root.GetNode("GAME").GetValue("version");

        // ------------------------------------------------------------------ the rules

        [Fact]
        public void LockThenUnlock_GivesTheSameFile_InEveryByte()
        {
            ConfigNode save = Save(Mark());
            string before = save.ToString();

            Assert.True(RaceSaveLock.Lock(save));
            Assert.Equal(RaceSaveLock.LockedVersion, Version(save));
            Assert.Equal("1.12.5", save.GetNode("GAME").GetValue(RaceSaveLock.RealVersionKey));
            // The version is the first line of the game, where a player looks for it.
            Assert.Equal("version", save.GetNode("GAME").values[0].name);
            // One line changed and one more.
            string[] plain = before.Split('\n'), locked = save.ToString().Split('\n');
            Assert.Equal(1, plain.Except(locked).Count());
            Assert.Equal(plain.Length + 1, locked.Length);

            Assert.True(RaceSaveLock.Unlock(save, out string real));
            Assert.Equal("1.12.5", real);
            Assert.Equal(before, save.ToString());
        }

        [Fact]
        public void LockedTwice_KeepsTheRealVersion()
        {
            ConfigNode save = Save(Mark());
            Assert.True(RaceSaveLock.Lock(save));
            string once = save.ToString();
            Assert.False(RaceSaveLock.Lock(save));
            Assert.Equal(once, save.ToString());
        }

        [Fact]
        public void ASinglePlayerSave_IsNeverTouched()
        {
            ConfigNode save = Save(null);
            string before = save.ToString();
            Assert.False(RaceSaveLock.Lock(save));
            Assert.False(RaceSaveLock.Unlock(save, out _));
            Assert.Equal(before, save.ToString());
        }

        [Fact]
        public void AMarkThisBuildCannotRead_IsLockedToo()
        {
            ConfigNode mark = new ConfigNode("SCENARIO");
            mark.AddValue("name", RaceFormat.ScenarioModuleName);
            mark.AddValue("raceLinkFormat", "999");
            Assert.True(RaceSaveLock.Lock(Save(mark)));
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("1.12")]
        [InlineData("1.12.5.3190")]
        [InlineData("1.x.5")]
        [InlineData("-1.2.3")]
        public void AVersionThatCouldNotBePutBack_IsLeftAlone(string version)
        {
            ConfigNode save = Save(Mark());
            if (version == null)
                save.GetNode("GAME").RemoveValue("version");
            else
                save.GetNode("GAME").SetValue("version", version);
            string before = save.ToString();
            Assert.False(RaceSaveLock.Lock(save));
            Assert.Equal(before, save.ToString());
        }

        [Fact]
        public void NoFileAtAll_IsNoFault()
        {
            Assert.False(RaceSaveLock.Lock(null));
            Assert.False(RaceSaveLock.Lock(new ConfigNode()));
            Assert.False(RaceSaveLock.Unlock(null, out _));
            Assert.False(RaceSaveLock.Unlock(new ConfigNode(), out _));
        }

        /// <summary>The kept version gone or damaged: the save opens all the same.</summary>
        [Theory]
        [InlineData(null, "1.12.5.3190 (WindowsPlayer x64)", "1.12.5")]
        [InlineData("junk", "1.12.4.3187 (WindowsPlayer x64)", "1.12.4")]
        [InlineData("", "junk", "1.12.5")]
        [InlineData(null, null, "1.12.5")]
        public void ALockedFileWithoutItsRealVersion_StillOpens(string kept, string full, string expected)
        {
            ConfigNode save = Save(Mark(), RaceSaveLock.LockedVersion);
            ConfigNode game = save.GetNode("GAME");
            if (kept != null)
                game.AddValue(RaceSaveLock.RealVersionKey, kept);
            game.RemoveValue("versionFull");
            if (full != null)
                game.AddValue("versionFull", full);
            Assert.True(RaceSaveLock.Unlock(save, out string real));
            Assert.Equal(expected, real);
            Assert.Equal(expected, Version(save));
            Assert.False(game.HasValue(RaceSaveLock.RealVersionKey));
        }

        /// <summary>The user guide's way back: one line put back by hand, and Parsek opens and locks it again.</summary>
        [Fact]
        public void TheVersionPutBackByHand_IsAPlainSaveAgain()
        {
            ConfigNode save = Save(Mark());
            string before = save.ToString();
            RaceSaveLock.Lock(save);
            save.GetNode("GAME").SetValue("version", "1.12.5");
            Assert.Equal(VersionAnswer.Compatible, StockCheck(Version(save)));
            Assert.False(RaceSaveLock.Unlock(save, out _));
            Assert.Equal(before, save.ToString());
            Assert.True(RaceSaveLock.Lock(save));
        }

        // ------------------------------------------------------------------ what stock makes of the version

        private enum VersionAnswer { Compatible, Refused }

        /// <summary>
        /// Decompiled <c>KSPUtil.CheckVersion(string, 0, 21, 0)</c>: anything but three parts is refused, and the
        /// three are numbers.
        /// </summary>
        private static VersionAnswer StockCheck(string version)
        {
            string[] parts = version.Split('.');
            if (parts.Length != 3)
                return VersionAnswer.Refused;
            int[] n = parts.Select(int.Parse).ToArray();
            return n[0] > 0 || n[1] >= 21 ? VersionAnswer.Compatible : VersionAnswer.Refused;
        }

        [Fact]
        public void TheLockedVersion_IsRefusedByEachOfStocksReaders()
        {
            // The load list and the game itself. The game reads the first three parts as numbers before it checks.
            Assert.Equal(VersionAnswer.Refused, StockCheck(RaceSaveLock.LockedVersion));
            Assert.Equal(new[] { 0, 0, 0 }, RaceSaveLock.LockedVersion.Split('.').Take(3).Select(int.Parse).ToArray());
            // The save upgrade (NodeUtil.GetCfgVersion) makes a System.Version of it: with a plain 0.0.0 it would run.
            Assert.ThrowsAny<Exception>(() => new Version(RaceSaveLock.LockedVersion));
            Assert.Equal(RaceSaveLock.ListedWithoutParsek, RaceSaveLock.ThreeNumbers(RaceSaveLock.LockedVersion));
            // No KSP writes it itself.
            Assert.NotEqual(RaceSaveLock.LockedVersion, RaceSaveLock.ThreeNumbers(RaceSaveLock.LockedVersion));
        }

        // ------------------------------------------------------------------ the patches, in stock's order

        [Fact]
        public void OnlyTheNodeThatBecomesTheFile_IsLocked()
        {
            var game = Uninitialized<Game>();
            ConfigNode revert = Save(Mark());
            RaceSaveLockGamePatch.Postfix(game, revert);
            Assert.Equal("1.12.5", Version(revert));

            RaceSaveLockScopePatch.Prefix(game, "quicksave", "race", out RaceSaveLockIo.Outer outer);
            ConfigNode other = Save(Mark()), file = Save(Mark());
            RaceSaveLockGamePatch.Postfix(Uninitialized<Game>(), other);
            RaceSaveLockGamePatch.Postfix(game, file);
            Assert.Equal("1.12.5", Version(other));
            Assert.Equal(RaceSaveLock.LockedVersion, Version(file));
            // Stock writes the list file inside the same call.
            Assert.Equal(RaceSaveLock.LockedVersion, Listed("quicksave", "race", "1.12.5", out string afterwards));
            Assert.Equal("1.12.5", afterwards);
            RaceSaveLockScopePatch.Finalizer(outer);

            ConfigNode later = Save(Mark());
            RaceSaveLockGamePatch.Postfix(game, later);
            Assert.Equal("1.12.5", Version(later));
            Assert.Contains(log, l => l.Contains("[Race]") && l.Contains("Save lock: set file=race/quicksave"));
        }

        [Fact]
        public void ASaveInsideASave_GivesTheOuterOneItsLockBack()
        {
            Game race = Uninitialized<Game>(), other = Uninitialized<Game>();
            RaceSaveLockScopePatch.Prefix(race, "persistent", "race", out RaceSaveLockIo.Outer none);
            RaceSaveLockGamePatch.Postfix(race, Save(Mark()));
            RaceSaveLockScopePatch.Prefix(other, "persistent", "career", out RaceSaveLockIo.Outer outer);
            RaceSaveLockGamePatch.Postfix(other, Save(null));
            Assert.Equal("1.12.5", Listed("persistent", "career", "1.12.5", out _));
            RaceSaveLockScopePatch.Finalizer(outer);
            Assert.Equal(RaceSaveLock.LockedVersion, Listed("persistent", "race", "1.12.5", out _));
            RaceSaveLockScopePatch.Finalizer(none);
        }

        [Fact]
        public void ARevertState_IsLockedInTheFileAlone()
        {
            var backup = Uninitialized<GameBackup>();
            ConfigNode config = Save(Mark());
            typeof(GameBackup).GetProperty("Config").GetSetMethod(true).Invoke(backup, new object[] { config });
            string before = config.ToString();
            RaceSaveLockBackupPatch.Prefix(backup, "persistent", "race", out ConfigNode state);
            Assert.Equal(RaceSaveLock.LockedVersion, Version(config));
            RaceSaveLockBackupPatch.Finalizer(state);
            Assert.Equal(before, config.ToString());
        }

        [Fact]
        public void AReadFile_IsOpened_AndItsNewListFileKeepsTheLock()
        {
            ConfigNode file = Save(Mark());
            string before = file.ToString();
            RaceSaveLock.Lock(file);
            RaceSaveUnlockFilePatch.Postfix("persistent", "race", file);
            Assert.Equal(before, file.ToString());
            Assert.Equal(RaceSaveLock.LockedVersion, Listed("persistent", "race", "1.12.5", out _));
            Assert.Contains(log, l => l.Contains("Save lock: opened file=race/persistent at=file version=1.12.5"));
            // Read again without the lock (put back by hand): the list says what the file says.
            RaceSaveUnlockFilePatch.Postfix("persistent", "race", file);
            Assert.Equal("1.12.5", Listed("persistent", "race", "1.12.5", out _));
            RaceSaveUnlockFilePatch.Postfix("missing", "race", null);
        }

        /// <summary>KSPCommunityFixes gives the next scene the node of the last save, and reads no file.</summary>
        [Fact]
        public void ALockedNodeHandedStraightToTheGame_IsOpenedThere()
        {
            ConfigNode node = Save(Mark());
            RaceSaveLock.Lock(node);
            RaceSaveUnlockGamePatch.Prefix(node, "persistent");
            Assert.Equal("1.12.5", Version(node));
            Assert.Contains(log, l => l.Contains("Save lock: opened file=persistent at=game version=1.12.5"));
        }

        [Fact]
        public void TheSwitchOff_WritesNoLock_AndStillOpensOne()
        {
            RaceSaveLockIo.Writes = false;
            ConfigNode save = Save(Mark());
            string before = save.ToString();
            Assert.False(RaceSaveLockIo.TryLock(save, "f"));
            Assert.Equal(before, save.ToString());
            RaceSaveLock.Lock(save);
            Assert.True(RaceSaveLockIo.Open(save, "f", "file"));
        }

        /// <summary>A lock Parsek itself could not open would lose the save at the next Space Center.</summary>
        [Theory]
        [InlineData(nameof(RaceSaveUnlockFilePatch), false)]
        [InlineData(nameof(RaceSaveUnlockGamePatch), false)]
        [InlineData("RaceSaveListReadPatch", true)]
        [InlineData("SomethingElse", true)]
        public void WithoutThePatchesThatOpenIt_NothingIsLocked(string failed, bool locks)
        {
            Assert.Equal(locks, RaceSaveLockIo.ReadersInPlace(new[] { "Another", failed }));
            Assert.True(RaceSaveLockIo.ReadersInPlace(new string[0]));
            // A class the sweep does not look at would be missing without a word.
            Assert.True(typeof(RaceSaveUnlockFilePatch).IsDefined(typeof(HarmonyPatch), false));
            Assert.True(typeof(RaceSaveUnlockGamePatch).IsDefined(typeof(HarmonyPatch), false));
            IReadOnlyList<string> before = ParsekHarmony.LastFailedPatchNames;
            try
            {
                ParsekHarmony.LastFailedPatchNames = new[] { "Another", failed };
                ConfigNode save = Save(Mark());
                string text = save.ToString();
                Assert.Equal(locks, RaceSaveLockIo.TryLock(save, "f"));
                Assert.Equal(!locks, save.ToString() == text);
            }
            finally
            {
                ParsekHarmony.LastFailedPatchNames = before;
            }
            // The names are the ones the startup sweep keeps.
            Assert.Equal(nameof(RaceSaveUnlockFilePatch), StartupNotices.PatchClassKey(typeof(RaceSaveUnlockFilePatch)));
            Assert.Equal(nameof(RaceSaveUnlockGamePatch), StartupNotices.PatchClassKey(typeof(RaceSaveUnlockGamePatch)));
        }

        // ------------------------------------------------------------------ the list file

        /// <summary>The version stock writes into the list file, and what its own object says afterwards.</summary>
        private static string Listed(string name, string folder, string version, out string afterwards)
        {
            RaceSaveListWritePatch.Prefix(name, folder, ref version, out string state);
            string written = version;
            RaceSaveListWritePatch.Finalizer(ref version, state);
            afterwards = version;
            return written;
        }

        [Theory]
        [InlineData("0.0.0.Parsek", true, 5L)]   // locked, and in order
        [InlineData("1.12.5", false, 5L)]        // another save: as stock decided
        [InlineData("0.20.0", false, 5L)]        // a really old one stays refused
        [InlineData("0.0.0", false, 0L)]         // written by a KSP without Parsek: read the save itself
        public void TheLoadWindows_ListALockedSaveAsAnyOther(string version, bool compatible, long time)
        {
            bool answer = false;
            long lastWrite = 5L;
            string shown = version;
            RaceSaveListReadPatch.Postfix(ref shown, ref answer, ref lastWrite);
            Assert.Equal(compatible, answer);
            Assert.Equal(time, lastWrite);
            Assert.NotEqual(RaceSaveLock.LockedVersion, shown);
        }

        [Fact]
        public void StocksListClass_HasTheMembersThePatchesName()
        {
            Type info = RaceSaveListReadPatch.Method("Load").DeclaringType;
            Assert.NotNull(RaceSaveListReadPatch.Method("SaveToMetaFile"));
            Assert.Equal(typeof(string), info.GetField("kspVersion").FieldType);
            Assert.Equal(typeof(bool), info.GetField("gameCompatible").FieldType);
            Assert.Equal(typeof(long), info.GetField("lastWriteTime").FieldType);
        }

        // ------------------------------------------------------------------ the whole file on disk

        /// <summary>
        /// A committed career fixture with a mark: locked, written, read back and opened, it is the file it was.
        /// </summary>
        [Fact]
        public void ACareerFile_ThroughTheDisk_ComesBackTheSame()
        {
            ConfigNode career = FixtureCorpus.LoadNode(Path.Combine(FixtureCorpus.HarnessSavesRoot(), "fresh-career", "persistent.sfs"));
            career.GetNode("GAME").AddNode(Mark());
            string dir = Path.Combine(Path.GetTempPath(), "parsek-lock-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                string plain = Path.Combine(dir, "plain.sfs"), locked = Path.Combine(dir, "locked.sfs"), back = Path.Combine(dir, "back.sfs");
                career.Save(plain);
                Assert.True(RaceSaveLock.Lock(career));
                career.Save(locked);
                Assert.NotEqual(File.ReadAllText(plain), File.ReadAllText(locked));
                ConfigNode read = ConfigNode.Load(locked);
                Assert.True(RaceSaveLock.Unlock(read, out _));
                read.Save(back);
                Assert.Equal(File.ReadAllText(plain), File.ReadAllText(back));
            }
            finally
            {
                Directory.Delete(dir, true);
            }
        }

        private static T Uninitialized<T>() where T : class
            => (T)System.Runtime.Serialization.FormatterServices.GetUninitializedObject(typeof(T));
    }
}
