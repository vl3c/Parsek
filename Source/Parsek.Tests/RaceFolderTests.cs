using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>The two folder adapters over real files, reading (multiplayer R1-08, R1-09): a read changes nothing.</summary>
    public class RaceFolderTests : IDisposable
    {
        private readonly string root = Path.Combine(Path.GetTempPath(), "parsek-race-" + Guid.NewGuid().ToString("N"));

        public RaceFolderTests()
        {
            Directory.CreateDirectory(Path.Combine(root, "own"));
            File.WriteAllText(Path.Combine(root, "race.cfg"), "a = 1\n");
            File.WriteAllText(Path.Combine(root, "own", "player.cfg"), "b = 2\n");
        }

        public void Dispose()
        {
            Directory.Delete(root, true);
        }

        private static string Read(IRaceFolder folder, string path, int maxBytes = 100)
        {
            byte[] bytes;
            string reason;
            bool ok = folder.TryRead(path, maxBytes, out bytes, out reason);
            Assert.Equal(ok, bytes != null);
            Assert.Equal(ok, reason == null);
            return ok ? System.Text.Encoding.ASCII.GetString(bytes) : reason;
        }

        [Fact]
        public void TheDirectoryIsTheOneEverySweepKeeps()
        {
            Assert.Equal(RaceDirectoryKeep.DirectoryName, RaceFolder.DirectoryName);
        }

        [Fact]
        public void Reads()
        {
            var folder = new RaceFolder(root);
            Assert.Equal("a = 1\n", Read(folder, "race.cfg"));
            Assert.Equal("b = 2\n", Read(folder, "own/player.cfg"));
            Assert.Equal("a = 1\n", Read(folder, "race.cfg", 6));
            Assert.Equal("too-large", Read(folder, "race.cfg", 5));
            Assert.Equal("not-found", Read(folder, "local.cfg"));
            Assert.Equal("not-found", Read(folder, "players/x/player.cfg"));
            Assert.StartsWith("io:", Read(folder, "own"));
            Assert.Equal("unsafe-path", Read(folder, "../race.cfg"));
            Assert.Equal("unsafe-path", Read(folder, null));
            Assert.Equal("no-root", Read(new RaceFolder(null), "race.cfg"));
        }

        [Fact]
        public void AFileSomeoneIsWriting_IsReadAnyway()
        {
            using (new FileStream(Path.Combine(root, "race.cfg"), FileMode.Open, FileAccess.ReadWrite,
                FileShare.ReadWrite | FileShare.Delete))
                Assert.Equal("a = 1\n", Read(new RaceFolder(root), "race.cfg"));
        }

        [Fact]
        public void TheSharedFolder_ListsNamesOnly_UpToItsLimit()
        {
            RaceSharedFolder shared = RaceSharedFolder.Open(root);
            Directory.CreateDirectory(Path.Combine(root, "players", "b"));
            Directory.CreateDirectory(Path.Combine(root, "players", "a"));
            File.WriteAllText(Path.Combine(root, "players", "desktop.ini"), "");
            string[] names;
            string reason;
            Assert.True(shared.TryList("players", 3, out names, out reason), reason);
            Assert.Null(reason);
            Assert.Equal(new[] { "a", "b", "desktop.ini" }, names);

            Assert.False(shared.TryList("players", 2, out names, out reason));
            Assert.Null(names);
            Assert.Equal("too-many-entries", reason);
            Assert.False(shared.TryList("flights", 3, out names, out reason));
            Assert.Equal("not-found", reason);
            Assert.False(shared.TryList("..", 3, out names, out reason));
            Assert.Equal("unsafe-path", reason);
            Assert.False(shared.TryList("race.cfg", 3, out names, out reason));
            Assert.False(string.IsNullOrEmpty(reason));

            byte[] bytes;
            Assert.True(shared.TryRead("race.cfg", 100, out bytes, out reason), reason);
            Assert.Equal(6, bytes.Length);
        }

        [Fact]
        public void ALocationThatIsNotSafe_IsNotOpened()
        {
            Assert.Null(RaceSharedFolder.Open(null));
            Assert.Null(RaceSharedFolder.Open("Sync"));
            Assert.Null(RaceSharedFolder.Open(root + "/../x"));
        }

        [Fact]
        public void NothingIsWritten()
        {
            Func<string[]> state = () => Directory.GetFileSystemEntries(root, "*", SearchOption.AllDirectories)
                .OrderBy(p => p, StringComparer.Ordinal).ToArray();
            string[] before = state();
            Read(new RaceFolder(root), "local.cfg");
            Read(new RaceFolder(root), "players/x/player.cfg");
            string[] names;
            string reason;
            RaceSharedFolder.Open(root).TryList("players", 9, out names, out reason);
            Assert.Equal(before, state());
        }
    }

    /// <summary>The two adapters' writes over real files (multiplayer R1-10): whole, new, and only their own taken back.</summary>
    [Collection("Sequential")]
    public class RaceFolderWriteTests : IDisposable
    {
        private static readonly byte[] Bytes = { 1, 2, 3 };

        private readonly string root = Path.Combine(Path.GetTempPath(), "parsek-race-" + Guid.NewGuid().ToString("N"));
        private bool rewatching;

        public RaceFolderWriteTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => { };
            RaceGate.Clear(out _);
            RaceFreeze.ResetForTesting();
            RaceFreeze.Install(() => rewatching);
            Directory.CreateDirectory(root);
        }

        public void Dispose()
        {
            RaceFreeze.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            if (Directory.Exists(root))
                Directory.Delete(root, true);
        }

        private string[] Entries()
        {
            return Directory.GetFileSystemEntries(root, "*", SearchOption.AllDirectories)
                .Select(p => p.Substring(root.Length + 1).Replace('\\', '/')).OrderBy(p => p, StringComparer.Ordinal).ToArray();
        }

        [Fact]
        public void ALocalWrite_MakesItsFolders_AndLeavesNoTemporaryFile()
        {
            RaceFolder folder = RaceFolder.ForSave(Path.Combine(root, "save"));
            string reason;
            Assert.True(folder.SafeWriteNew("own/player.cfg", Bytes, out reason), reason);
            Assert.Null(reason);
            Assert.Equal(new[] { "save", "save/Parsek", "save/Parsek/Race", "save/Parsek/Race/own",
                "save/Parsek/Race/own/player.cfg" }, Entries());
            byte[] back;
            Assert.True(folder.TryRead("own/player.cfg", 10, out back, out reason), reason);
            Assert.Equal(Bytes, back);
        }

        [Fact]
        public void AFileThatIsThere_IsNeverReplaced()
        {
            File.WriteAllText(Path.Combine(root, "race.cfg"), "theirs");
            RaceSharedFolder shared = RaceSharedFolder.Open(root);
            string reason;
            Assert.False(shared.SafeWriteNew("race.cfg", Bytes, out reason));
            Assert.Equal("already-exists", reason);
            Directory.CreateDirectory(Path.Combine(root, "local.cfg"));
            Assert.False(new RaceFolder(root).SafeWriteNew("local.cfg", Bytes, out reason));
            Assert.Equal("already-exists", reason);
            Assert.True(shared.UndoWrites());
            Assert.Equal("theirs", File.ReadAllText(Path.Combine(root, "race.cfg")));
            Assert.Equal(new[] { "local.cfg", "race.cfg" }, Entries());
        }

        [Fact]
        public void AWriteOver_ReplacesTheFileWhole()
        {
            var folder = new RaceFolder(root);
            string path = Path.Combine(root, "local.cfg"), reason;
            Assert.True(folder.Replace("local.cfg", new byte[] { 9, 9, 9, 9 }, out reason), reason);
            Assert.True(folder.Replace("local.cfg", Bytes, out reason), reason);
            Assert.Null(reason);
            Assert.Equal(Bytes, File.ReadAllBytes(path));
            Assert.Equal(new[] { "local.cfg" }, Entries());

            Assert.False(folder.Replace("../local.cfg", Bytes, out reason));
            Assert.Equal("unsafe-path", reason);
            rewatching = true;
            Assert.False(folder.Replace("local.cfg", new byte[] { 7 }, out reason));
            Assert.StartsWith("frozen:", reason);
            rewatching = false;
            File.Delete(path);
            Directory.CreateDirectory(path);
            Assert.False(folder.Replace("local.cfg", Bytes, out reason));
            Assert.False(string.IsNullOrEmpty(reason));
            Assert.Equal(new[] { "local.cfg" }, Entries());
        }

        /// <summary>The game ended between the two renames of a swap: the old file is under another name.</summary>
        [Fact]
        public void AReplaceCutOffHalfWay_IsPutBack_AndNotWhileFrozen()
        {
            string path = Path.Combine(root, "local.cfg"), aside = path + ".bak." + new string('a', 32);
            File.WriteAllBytes(aside, InMemoryBytes(Parsek.Tests.Generators.InMemoryRaceFolder.LocalCfg()));
            File.WriteAllBytes(path + ".tmp", Bytes);
            RaceLink link = RaceSessionTests.Link();
            var folder = new RaceFolder(root);
            rewatching = true;
            Assert.Null(RaceSession.Open(link, folder).Local);
            Assert.True(File.Exists(aside));
            rewatching = false;
            Assert.Equal("Vera", RaceSession.Open(link, folder).Local.DisplayName);
            Assert.False(File.Exists(aside) || File.Exists(path + ".tmp"));
            string kept = Assert.Single(Entries(), e => e != "local.cfg");
            Assert.StartsWith("local.cfg.interrupted-tmp.", kept);
            folder.RepairReplace("../local.cfg");
            new RaceFolder(null).RepairReplace("local.cfg");
        }

        [Theory]
        [InlineData("\\\\pc\\race", null)]
        [InlineData("//pc/race", null)]
        [InlineData("race", false)]
        [InlineData("", false)]
        [InlineData(null, false)]
        public void AFolderOnANetworkIsNotAskedFor(string path, bool? expected)
        {
            Assert.Equal(expected, RaceSharedFolder.IsThere(path));
        }

        // GetDriveTypeW's numbers: 0 unknown, 1 no such drive, 2 a stick, 3 a disk, 4 a network folder.
        [Theory]
        [InlineData(0u, null)]
        [InlineData(1u, false)]
        [InlineData(2u, false)]
        [InlineData(3u, false)]
        [InlineData(4u, null)]
        public void TheKindOfADriveIsAskedForItsLetterOnly(uint kind, bool? expected)
        {
            var asked = new List<char>();
            Assert.Equal(expected, RaceSharedFolder.IsThere("Q:\\" + Path.GetFileName(root), letter =>
            {
                asked.Add(letter);
                return kind;
            }));
            Assert.Equal(new[] { 'Q' }, asked);
        }

        [Fact]
        public void NothingOfTheRaceAsksForEveryDrive()
        {
            foreach (string file in Directory.GetFiles(Path.Combine(FixtureCorpus.RepoRoot(), "Source", "Parsek", "RaceWorld"), "*.cs"))
                Assert.False(SourceTextCache.ReadAllText(file).Contains("new DriveInfo"), Path.GetFileName(file));
        }

        [Fact]
        public void AFolderOfThisPcIsAskedFor()
        {
            Assert.Equal(true, RaceSharedFolder.IsThere(root));
            Assert.Equal(false, RaceSharedFolder.IsThere(Path.Combine(root, "gone")));
        }

        private static byte[] InMemoryBytes(ConfigNode node)
        {
            return System.Text.Encoding.UTF8.GetBytes(Parsek.Tests.Generators.InMemoryRaceFolder.CfgText(node));
        }

        [Fact]
        public void NothingIsWritten_WhileFrozen_OrOutsideTheFolder()
        {
            RaceSharedFolder shared = RaceSharedFolder.Open(root);
            string reason;
            Assert.False(shared.SafeWriteNew("../race.cfg", Bytes, out reason));
            Assert.Equal("unsafe-path", reason);
            rewatching = true;
            Assert.False(shared.SafeWriteNew("race.cfg", Bytes, out reason));
            Assert.StartsWith("frozen:", reason);
            Assert.False(new RaceFolder(root).SafeWriteNew("race.cfg", Bytes, out reason));
            Assert.StartsWith("frozen:", reason);
            Assert.False(shared.CanWrite(out reason));
            Assert.StartsWith("frozen:", reason);
            Assert.Empty(Entries());
        }

        [Fact]
        public void Replace_WritesWhole_OverWhatIsThere_AndNotWhileFrozen()
        {
            var folder = new RaceFolder(root);
            string reason;
            Assert.True(folder.Replace("own/deep/index.cfg", new byte[] { 1 }, out reason), reason);
            Assert.True(folder.Replace("own/deep/index.cfg", new byte[] { 2, 3 }, out reason), reason);
            string path = Path.Combine(root, "own", "deep", "index.cfg");
            Assert.Equal(new byte[] { 2, 3 }, File.ReadAllBytes(path));
            Assert.Equal(path, Assert.Single(Directory.GetFiles(Path.GetDirectoryName(path))));
            Assert.False(folder.Replace("../x", new byte[1], out reason));
            Assert.Equal("unsafe-path", reason);
            Directory.CreateDirectory(Path.Combine(root, "own", "taken"));
            Assert.False(folder.Replace("own/taken", new byte[1], out reason));
            Assert.StartsWith("io:", reason);
            rewatching = true;
            Assert.False(folder.Replace("own/deep/index.cfg", new byte[1], out reason));
            Assert.Equal("frozen:rewatch", reason);
            Assert.Equal(new byte[] { 2, 3 }, File.ReadAllBytes(path));
        }

        [Fact]
        public void ASharedFolderThatIsNotThere_IsNotMade()
        {
            string gone = Path.Combine(root, "gone");
            RaceSharedFolder shared = RaceSharedFolder.Open(gone);
            string reason;
            Assert.False(shared.CanWrite(out reason));
            Assert.Equal("not-found", reason);
            Assert.False(shared.SafeWriteNew("race.cfg", Bytes, out reason));
            Assert.Equal("not-found", reason);
            Assert.Empty(Entries());
        }

        [Fact]
        public void CanWrite_LeavesNothing()
        {
            string reason;
            Assert.True(RaceSharedFolder.Open(root).CanWrite(out reason), reason);
            Assert.Null(reason);
            Assert.Empty(Entries());
        }

        [Fact]
        public void Undo_TakesBackItsOwnOnly()
        {
            RaceSharedFolder shared = RaceSharedFolder.Open(root);
            string reason;
            Assert.True(shared.SafeWriteNew("players/p_1/player.cfg", Bytes, out reason), reason);
            Assert.True(shared.SafeWriteNew("race.cfg", Bytes, out reason), reason);
            Directory.CreateDirectory(Path.Combine(root, "players", "p_2"));
            File.WriteAllText(Path.Combine(root, "players", "p_2", "player.cfg"), "x");
            rewatching = true;
            Assert.False(shared.UndoWrites());
            Assert.True(File.Exists(Path.Combine(root, "race.cfg")));
            rewatching = false;
            Assert.True(shared.UndoWrites());
            Assert.Equal(new[] { "players", "players/p_2", "players/p_2/player.cfg" }, Entries());
        }

        [Fact]
        public void TheLocalFolder_ListsMovesAndRemoves()
        {
            var folder = new RaceFolder(root);
            string reason;
            string[] names;
            Assert.False(folder.TryList("own", 5, out names, out reason));
            Assert.Equal("not-found", reason);
            Assert.True(folder.SafeWriteNew("own/a", Bytes, out reason), reason);
            Assert.True(folder.SafeWriteNew("own/b", Bytes, out reason), reason);
            Assert.True(folder.TryList("own", 5, out names, out reason), reason);
            Assert.Equal(new[] { "a", "b" }, names);

            Assert.False(folder.Move("own/a", "own/b", out reason));
            Assert.Equal("already-exists", reason);
            Assert.False(folder.Move("own/c", "own/d", out reason));
            Assert.Equal("not-found", reason);
            Assert.False(folder.Move("own/a", "../d", out reason));
            Assert.Equal("unsafe-path", reason);
            Assert.False(folder.Exists("../" + Path.GetFileName(root) + "/own/a"));
            Assert.False(folder.Exists("own"));
            Assert.True(folder.Move("own/a", "held/x/a", out reason), reason);
            Assert.Null(reason);
            Assert.True(folder.Exists("held/x/a"));
            Assert.False(folder.Exists("own/a"));

            Assert.True(folder.Delete("held/x/a", out reason), reason);
            Assert.True(folder.Delete("held/x/a", out reason), reason);
            Assert.True(folder.Delete("nowhere/a", out reason), reason);
            Assert.False(folder.Delete("../a", out reason));
            Assert.Equal("unsafe-path", reason);

            rewatching = true;
            Assert.False(folder.Move("own/b", "own/c", out reason));
            Assert.StartsWith("frozen:", reason);
            Assert.False(folder.Delete("own/b", out reason));
            Assert.StartsWith("frozen:", reason);
            Assert.Equal(new[] { "held", "held/x", "own", "own/b" }, Entries());
        }

        [Fact]
        public void Undo_WhileTheFolderIsOutOfReach_IsNotClean_AndCanBeFinished()
        {
            RaceSharedFolder shared = RaceSharedFolder.Open(root);
            string reason;
            Assert.True(shared.SafeWriteNew("players/p_1/player.cfg", Bytes, out reason), reason);
            string away = root + "-away";
            Directory.Move(root, away);
            try
            {
                Assert.False(shared.UndoWrites());
            }
            finally
            {
                Directory.Move(away, root);
            }
            Assert.Equal(new[] { "players", "players/p_1", "players/p_1/player.cfg" }, Entries());
            Assert.True(shared.UndoWrites());
            Assert.Empty(Entries());
        }

        [Fact]
        public void Undo_WhenAFolderInItIsGone_IsClean()
        {
            RaceSharedFolder shared = RaceSharedFolder.Open(root);
            string reason;
            Assert.True(shared.SafeWriteNew("players/p_1/player.cfg", Bytes, out reason), reason);
            Directory.Delete(Path.Combine(root, "players"), true);
            Assert.True(shared.UndoWrites());
        }

        private bool Write(RaceWriteTrail trail, out string reason)
        {
            return RaceFolder.TryWriteNewFile(Path.Combine(root, "race.cfg"), Bytes, trail, out reason);
        }

        [Fact]
        public void ARenameThatHappened_AndReportsAFailure_IsTakenBack()
        {
            string reason;
            var trail = new RaceWriteTrail(root, (from, to) => { File.Move(from, to); throw new IOException(); }, ms => { });
            Assert.True(Write(trail, out reason), reason);
            Assert.True(trail.Undo());
            Assert.Empty(Entries());

            // The file cannot even be read at that moment, so the write counts as failed.
            FileStream held = null;
            trail = new RaceWriteTrail(root, (from, to) =>
            {
                File.Move(from, to);
                held = new FileStream(to, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
                throw new IOException();
            }, ms => { });
            Assert.False(Write(trail, out reason));
            Assert.Equal("io:IOException", reason);
            Assert.False(trail.Undo());
            Assert.Equal(new[] { "race.cfg" }, Entries());
            held.Dispose();
            Assert.True(trail.Undo());
            Assert.Empty(Entries());
        }

        /// <summary>A vanished drive or network share has no folder above it: the way up ends at a null.</summary>
        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("parsek-no-such-folder/a/b")]
        public void AFolderWithNothingAboveIt_IsNotMade(string directory)
        {
            var made = new List<string>();
            Assert.Throws<IOException>(() => RaceFolder.MakeDirectories(directory, made, null));
            Assert.Empty(made);
            Assert.False(Directory.Exists("parsek-no-such-folder"));
        }

        [Fact]
        public void ASharedFolderThatIsGone_IsNotMadeByAWriteIntoIt()
        {
            string gone = Path.Combine(root, "sync"), reason;
            var trail = new RaceWriteTrail(gone);
            Assert.False(RaceFolder.TryWriteNewFile(Path.Combine(gone, "players", "a"), Bytes, trail, out reason));
            Assert.Equal("io:IOException", reason);
            Assert.Empty(Entries());
            Assert.Empty(trail.Directories);
        }

        [Fact]
        public void AnotherPlayersFileUnderTheName_IsKept()
        {
            string reason;
            var trail = new RaceWriteTrail(root, (from, to) => { File.WriteAllText(to, "theirs"); File.Move(from, to); }, ms => { });
            Assert.False(Write(trail, out reason));
            Assert.Equal("already-exists", reason);
            Assert.True(trail.Undo());
            Assert.Equal("theirs", File.ReadAllText(Path.Combine(root, "race.cfg")));
            Assert.Equal(new[] { "race.cfg" }, Entries());
        }

        [Fact]
        public void ABriefLock_IsWaitedOut_AndALongOneIsNot()
        {
            string reason;
            int locked = 2, waited = 0;
            var trail = new RaceWriteTrail(root, (from, to) =>
            {
                if (locked-- > 0)
                    throw new IOException();
                File.Move(from, to);
            }, ms => waited += ms);
            Assert.True(Write(trail, out reason), reason);
            Assert.Equal(30, waited);
            Assert.True(trail.Undo());
            Assert.Equal(30, waited);

            waited = 0;
            trail = new RaceWriteTrail(root, (from, to) => { throw new UnauthorizedAccessException(); }, ms => waited += ms);
            Assert.False(Write(trail, out reason));
            Assert.Equal("io:UnauthorizedAccessException", reason);
            Assert.InRange(waited, 100, RaceWriteTrail.MaxWaitMs);
            Assert.True(trail.Undo());
            Assert.Empty(Entries());
        }

        [Fact]
        public void AnUndo_ThatALongLockStops_CanBeFinished_FoldersToo()
        {
            var trail = new RaceWriteTrail(root, null, ms => { });
            string path = Path.Combine(root, "players", "p_1", "player.cfg"), reason;
            Assert.True(RaceFolder.TryWriteNewFile(path, Bytes, trail, out reason), reason);
            using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                Assert.False(trail.Undo());
            Assert.True(trail.Undo());
            Assert.Empty(Entries());
        }

        [Fact]
        public void AnUndo_WaitsForABriefLock()
        {
            FileStream held = null;
            var trail = new RaceWriteTrail(root, null, ms => held.Dispose());
            string reason;
            Assert.True(Write(trail, out reason), reason);
            held = new FileStream(Path.Combine(root, "race.cfg"), FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            Assert.True(trail.Undo());
            Assert.Empty(Entries());
        }
    }
}
