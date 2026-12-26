using System;
using System.IO;
using System.Linq;
using System.Text;
using Parsek.Tests.Generators;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>The writers of the race's files and mark: what they write, their own readers read (multiplayer R1-10).</summary>
    public class RaceManifestWriteTests
    {
        private static ConfigNode ThroughText(ConfigNode node)
        {
            byte[] bytes;
            string reason;
            Assert.True(RaceCfgText.TryFormat(node, out bytes, out reason), reason);
            return RaceCreatePlanTests.Parse(bytes);
        }

        private static RaceManifest Race()
        {
            var difficulty = new ConfigNode("DIFFICULTY");
            difficulty.AddValue("CanQuickLoad", "False");
            var mods = new ConfigNode("MOD_LIST");
            mods.AddNode("MOD").AddValue("id", "Parsek");
            return new RaceManifest
            {
                RaceFormat = 1,
                RaceId = InMemoryRaceFolder.RaceId,
                Name = "Mun = Bust",
                CreatedRealTime = RaceCreatePlanTests.Now,
                GameMode = "SANDBOX",
                Difficulty = difficulty,
                DifficultyDigest = "abc",
                LadderId = RaceFormat.LadderStandard1,
                DateUnit = "SECOND",
                Calendar = "EARTH",
                AlternateSites = true,
                EndRealTime = RaceCreatePlanTests.Now.AddHours(1),
                NoRetakes = true,
                SiteTableId = RaceFormat.SiteTableKerbinEquator1,
                ContentTableId = "race-content-1",
                AllowUnscoredPlay = false,
                PartSets = new[] { "breaking-ground" },
                ParsekVersion = "1.0.3",
                ModList = mods,
            };
        }

        [Fact]
        public void RaceCfg_BytePin()
        {
            // Every player's game reads this file for as long as the race lives.
            string expected = string.Join("\r\n", new[]
            {
                "raceFormat = 1",
                "raceId = " + InMemoryRaceFolder.RaceId,
                "name = Mun = Bust",
                "createdRealTime = 2026-12-22T18:30:05Z",
                "gameMode = SANDBOX",
                "difficultyDigest = abc",
                "ladderId = " + RaceFormat.LadderStandard1,
                "dateUnit = SECOND",
                "calendar = EARTH",
                "alternateSites = True",
                "endRealTime = 2026-12-22T19:30:05Z",
                "noRetakes = True",
                "testGame = False",
                "siteTableId = " + RaceFormat.SiteTableKerbinEquator1,
                "contentTableId = race-content-1",
                "allowUnscoredPlay = False",
                "parsekVersion = 1.0.3",
                "DIFFICULTY", "{", "\tCanQuickLoad = False", "}",
                "PART_SETS", "{", "\tSET = breaking-ground", "}",
                "MOD_LIST", "{", "\tMOD", "\t{", "\t\tid = Parsek", "\t}", "}",
                "",
            });
            byte[] bytes = null;
            string reason = null;
            RaceCodecCells.InGerman(() => RaceCfgText.TryFormat(RaceManifestCodec.WriteRace(Race()), out bytes, out reason));
            Assert.Null(reason);
            Assert.Equal(expected, Encoding.UTF8.GetString(bytes));
        }

        [Fact]
        public void Race_RoundTrips()
        {
            RaceManifest race = Race(), back;
            string reason;
            Assert.True(RaceManifestCodec.TryReadRace(ThroughText(RaceManifestCodec.WriteRace(race)), out back, out reason), reason);
            Assert.Equal(race.Name, back.Name);
            Assert.Equal(race.CreatedRealTime, back.CreatedRealTime);
            Assert.Equal(race.EndRealTime, back.EndRealTime);
            Assert.True(back.NoRetakes && back.AlternateSites);
            Assert.False(back.TestGame);
            Assert.Equal("Mun = Bust", back.Title);
            Assert.Equal(race.PartSets, back.PartSets);
            Assert.Equal("race-content-1", back.ContentTableId);
            Assert.False(back.AllowUnscoredPlay);
            // Allowed is what a file says that does not name it, as in the bytes above.
            Assert.True(back.AllowTeleportTest);
            Assert.Equal("False", back.Difficulty.GetValue("CanQuickLoad"));
            Assert.Equal("Parsek", back.ModList.GetNode("MOD").GetValue("id"));

            race.EndRealTime = null;
            race.AllowTeleportTest = false;
            Assert.Equal("False", RaceManifestCodec.WriteRace(race).GetValue("allowTeleportTest"));
            race.PartSets = new string[0];
            Assert.True(RaceManifestCodec.TryReadRace(ThroughText(RaceManifestCodec.WriteRace(race)), out back, out reason), reason);
            Assert.Null(back.EndRealTime);
            Assert.False(back.AllowTeleportTest);
            Assert.Empty(back.PartSets);

            // No table in this build: the key is left out, not written empty.
            race.ContentTableId = null;
            Assert.False(RaceManifestCodec.WriteRace(race).HasValue("contentTableId"));
        }

        [Fact]
        public void TestGame_RoundTrips_AndAFileWithoutTheKeyIsANormalGame()
        {
            RaceManifest race = Race(), back;
            race.TestGame = true;
            string reason;
            ConfigNode node = ThroughText(RaceManifestCodec.WriteRace(race));
            Assert.True(RaceManifestCodec.TryReadRace(node, out back, out reason), reason);
            Assert.True(back.TestGame);
            Assert.Equal("Mun = Bust - Test game", back.Title);

            node.RemoveValue("testGame");
            Assert.True(RaceManifestCodec.TryReadRace(node, out back, out reason), reason);
            Assert.False(back.TestGame);
            node.AddValue("testGame", "maybe");
            Assert.False(RaceManifestCodec.TryReadRace(node, out back, out reason));
            Assert.Equal("bad-value:testGame", reason);
        }

        [Fact]
        public void Player_RoundTrips()
        {
            var player = new PlayerManifest(InMemoryRaceFolder.LocalPlayerId, "V\u00e9ra \ud83d\ude80", 3, 2, RaceCreatePlanTests.Now, InMemoryRaceFolder.RaceId);
            PlayerManifest back;
            string reason;
            Assert.True(RaceManifestCodec.TryReadPlayer(ThroughText(RaceManifestCodec.WritePlayer(player)), out back, out reason), reason);
            Assert.Equal(player.RaceId, back.RaceId);
            Assert.Equal(player.PlayerId, back.PlayerId);
            Assert.Equal(player.DisplayName, back.DisplayName);
            Assert.Equal(3, back.Look);
            Assert.Equal(2, back.SiteSlot);
            Assert.Equal(player.JoinedRealTime, back.JoinedRealTime);
        }

        [Fact]
        public void Local_RoundTrips_WithEveryOptionalKeyAndWithNone()
        {
            var show = new ConfigNode("SHOW");
            show.AddValue("rivals", "False");
            var told = new ConfigNode("TOLD");
            told.AddNode("ROW").AddValue("id", "Mun/Landing");
            var local = new RaceLocal
            {
                SharedFolderPath = "\\\\server\\share\\My race",
                DisplayName = "Vera",
                Look = 1,
                LastSyncRealTime = "2026-12-22T18:30:05Z",
                LastStandingDigest = "abc",
                FirstImportDone = false,
                Show = show,
                Told = told,
            };
            RaceLocal back;
            string reason;
            Assert.True(RaceManifestCodec.TryReadLocal(ThroughText(RaceManifestCodec.WriteLocal(local)), out back, out reason), reason);
            Assert.Equal(local.SharedFolderPath, back.SharedFolderPath);
            Assert.Equal(local.LastSyncRealTime, back.LastSyncRealTime);
            Assert.Equal("abc", back.LastStandingDigest);
            Assert.False(back.FirstImportDone);
            Assert.Equal("False", back.Show.GetValue("rivals"));
            Assert.Equal("Mun/Landing", back.Told.GetNode("ROW").GetValue("id"));
            // Written over the file it came from, each is there once.
            Assert.Equal(2, RaceManifestCodec.WriteLocal(back, RaceManifestCodec.WriteLocal(local)).CountNodes);

            ConfigNode bare = RaceManifestCodec.WriteLocal(new RaceLocal { DisplayName = "Vera" });
            Assert.Equal(new[] { "displayName", "look" }, bare.values.Cast<ConfigNode.Value>().Select(v => v.name));
            Assert.Equal(0, bare.CountNodes);
        }

        [Theory]
        [InlineData("")]
        [InlineData("making-history,restock-plus")]
        public void Link_RoundTripsThroughASaveFile(string sets)
        {
            string[] partSets = sets.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries);
            var link = new RaceLink(RaceFormat.LinkCurrent, InMemoryRaceFolder.RaceId, InMemoryRaceFolder.LocalPlayerId, 0,
                RaceFormat.SiteTableKerbinEquator1, RaceFormat.LadderStandard1, "SECOND", "KERBIN", false, "CAREER", "abc", partSets,
                partSets.Length > 0 ? "race-content-1" : null, partSets.Length == 0);
            var root = new ConfigNode();
            ConfigNode node = root.AddNode("GAME").AddNode("SCENARIO");
            node.AddValue("name", RaceFormat.ScenarioModuleName);
            RaceLinkCodec.Write(node, link);
            string file = Path.Combine(Path.GetTempPath(), "parsek-link-" + Guid.NewGuid().ToString("N") + ".sfs");
            try
            {
                root.Save(file);
                RaceLink back;
                string reason;
                Assert.True(RaceLinkCodec.TryRead(ScenarioNodeLookup.FindInGameNode(
                    ConfigNode.Load(file).GetNode("GAME"), RaceFormat.ScenarioModuleName), out back, out reason), reason);
                Assert.True(RaceGate.SameLink(link, back));
            }
            finally
            {
                File.Delete(file);
            }
        }

        [Fact]
        public void Stamp_AndIds_RoundTrip()
        {
            DateTime back;
            RaceCodecCells.InGerman(() => Assert.Equal("2026-12-22T18:30:05Z", RaceTimestamp.Format(RaceCreatePlanTests.Now.AddMilliseconds(900))));
            Assert.True(RaceTimestamp.TryParse(RaceTimestamp.Format(RaceCreatePlanTests.Now), out back));
            Assert.Equal(RaceCreatePlanTests.Now, back);
            Assert.True(RaceIds.IsRaceId(RaceIds.NewRaceId()));
            Assert.True(RaceIds.IsPlayerId(RaceIds.NewPlayerId()));
        }

        [Fact]
        public void Format_RefusesWhatWouldNotReadBack()
        {
            foreach (string bad in new[] { "a{", "a//b", "a\nb = c\n{" })
            {
                var node = new ConfigNode();
                node.AddValue("ok", "1");
                node.values[0].value = bad;
                byte[] bytes;
                string reason;
                Assert.False(RaceCfgText.TryFormat(node, out bytes, out reason), bad);
                Assert.Null(bytes);
                Assert.NotNull(reason);
            }
            Assert.Equal("a_b_c_ d", RaceCfgText.CleanValue(" a{b/c} d"));
        }
    }
}
