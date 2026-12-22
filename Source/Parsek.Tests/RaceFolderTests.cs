using System;
using System.IO;
using System.Linq;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>The two folder adapters over real files (multiplayer R1-08, R1-09): they read, and only read.</summary>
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
}
