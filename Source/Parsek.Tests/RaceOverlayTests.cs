using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Parsek.Tests.Generators;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The committed race overlays (multiplayer T-48) are what the mod's own code makes today, and a race
    /// session reads each as the seat it says.
    /// </summary>
    [Collection("Sequential")]
    public class RaceOverlayTests : IDisposable
    {
        private const string WriteEnv = "PARSEK_WRITE_RACE_FIXTURES";

        internal static string Root => Path.Combine(FixtureCorpus.RepoRoot(), "harness", "fixtures", "race-overlay");

        public RaceOverlayTests()
        {
            ParsekLog.SuppressLogging = true;
            RaceContentTables.ExtraForTesting = RaceOverlays.Table();
        }

        public void Dispose()
        {
            RaceContentTables.ExtraForTesting = null;
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        public static IEnumerable<object[]> Committed() => RaceOverlays.All.Keys.Select(name => new object[] { name });

        private static Dictionary<string, byte[]> There()
        {
            return Directory.GetFiles(Root, "*", SearchOption.AllDirectories)
                .Select(p => p.Substring(Root.Length + 1).Replace('\\', '/')).Where(p => p != "README.md")
                .ToDictionary(p => p, p => File.ReadAllBytes(Path.Combine(Root, p)));
        }

        [Fact]
        public void TheCommittedOverlays_AreWhatTheModMakesToday()
        {
            Dictionary<string, byte[]> now = RaceOverlays.All
                .SelectMany(o => o.Value().Select(f => new KeyValuePair<string, byte[]>(o.Key + "/" + f.Key, f.Value)))
                .ToDictionary(f => f.Key, f => f.Value);
            if (Environment.GetEnvironmentVariable(WriteEnv) == "1")
            {
                foreach (string gone in There().Keys.Except(now.Keys))
                    File.Delete(Path.Combine(Root, gone));
                foreach (KeyValuePair<string, byte[]> file in now)
                {
                    string path = Path.Combine(Root, file.Key);
                    Directory.CreateDirectory(Path.GetDirectoryName(path));
                    File.WriteAllBytes(path, file.Value);
                }
            }
            Dictionary<string, byte[]> there = There();
            string[] other = now.Keys.Union(there.Keys).Where(f => !now.ContainsKey(f) || !there.ContainsKey(f) || !now[f].SequenceEqual(there[f])).ToArray();
            Assert.True(other.Length == 0, string.Join(", ", other) + "; run this test with " + WriteEnv + "=1");
        }

        [Theory]
        [MemberData(nameof(Committed))]
        public void ACommittedOverlay_IsATestGameASessionOpens(string name)
        {
            ConfigNode mark;
            RaceLink link = Link(name, out mark);
            var folder = new InMemoryRaceFolder();
            string files = name + "/Race/";
            foreach (KeyValuePair<string, byte[]> file in There().Where(f => f.Key.StartsWith(files, StringComparison.Ordinal)))
                folder.Files[file.Key.Substring(files.Length)] = file.Value;

            RaceSession session = RaceSession.Open(link, folder);
            Assert.Equal("slot" + link.SiteSlot, name.Split('/')[1]);
            Assert.Equal("7, 5, 8, 6", mark.GetValue("scene"));
            Assert.True(session.Manifest.TestGame);
            Assert.Equal(link.SiteSlot == 0 ? "Ana" : "Bob", session.DisplayName);
            Assert.Equal(new object[] { RaceOverlays.ContentTableId, session.Manifest.AllowUnscoredPlay, session.Manifest.GameMode },
                new object[] { link.ContentTableId, link.AllowUnscoredPlay, link.GameMode });
            string local = Encoding.UTF8.GetString(folder.Files[RaceManifestCodec.LocalFileName]);
            Assert.Equal("sharedFolderPath = ${raceShared}", local.Split('\n').Single(l => l.Contains("sharedFolderPath")).Trim());
        }

        internal static RaceLink Link(string name, out ConfigNode mark)
        {
            mark = ConfigNode.Parse(File.ReadAllText(Path.Combine(Root, name, "race-scenario.cfg"))).GetNode("SCENARIO");
            RaceLink link;
            string reason;
            Assert.True(RaceLinkCodec.TryRead(mark, out link, out reason), reason);
            return link;
        }
    }
}
