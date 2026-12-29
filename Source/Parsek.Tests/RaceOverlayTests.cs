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
            string table = name.StartsWith("cs-career", StringComparison.Ordinal) || name.StartsWith("plain-", StringComparison.Ordinal) ? null : RaceOverlays.ContentTableId;
            Assert.Equal(new object[] { table, session.Manifest.AllowUnscoredPlay, session.Manifest.GameMode },
                new object[] { link.ContentTableId, link.AllowUnscoredPlay, link.GameMode });
            string local = Encoding.UTF8.GetString(folder.Files[RaceManifestCodec.LocalFileName]);
            Assert.Equal("sharedFolderPath = ${raceShared}", local.Split('\n').Single(l => l.Contains("sharedFolderPath")).Trim());
        }

        /// <summary>
        /// The race campaign's saves and the folders its lanes are staged with are one race: the same
        /// <c>race.cfg</c>, and each player's record there is the one in their save.
        /// </summary>
        [Theory]
        [InlineData("campaign-start", "cs-career/slot0 cs-career/slot2", 3)]
        [InlineData("campaign-rival", "cs-career/slot0 cs-career/slot2", 15)]
        [InlineData("campaign-rival-goes-on", "cs-career/slot0 cs-career/slot2", 8)]
        [InlineData("campaign-noretakes", "cs-career-noretakes/slot2", 7)]
        [InlineData("weeks-away", "cs-career/slot0 cs-career/slot2", 125)]
        [InlineData("friend-nearby", "plain-sandbox/slot0", 11)]
        [InlineData("rival-pauses", "plain-sandbox/slot0", 14)]
        [InlineData("science-start", "plain-science/slot0", 2)]
        public void TheCampaignsSavesAndAFolderOfIts_AreOneRace(string name, string saves, int files)
        {
            string folder = Path.Combine(FixtureCorpus.RepoRoot(), "harness", "fixtures", "race", name);
            foreach (string overlay in saves.Split(' '))
            {
                ConfigNode mark;
                RaceLink link = Link(overlay, out mark);
                string save = Path.Combine(Root, overlay, "Race");
                Assert.Equal(File.ReadAllBytes(Path.Combine(folder, RaceManifestCodec.RaceFileName)),
                    File.ReadAllBytes(Path.Combine(save, RaceManifestCodec.RaceFileName)));
                Assert.Equal(File.ReadAllBytes(Path.Combine(folder, RacePaths.SharedPlayers, link.PlayerId, RaceManifestCodec.PlayerFileName)),
                    File.ReadAllBytes(Path.Combine(save, RaceSession.OwnPlayerPath)));
            }
            Assert.Equal(files, Directory.GetFiles(folder, "*", SearchOption.AllDirectories).Length);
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
