using System;
using System.Globalization;
using System.Threading;
using Parsek.Tests.Generators;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>The shared cells of the three race file codecs (multiplayer R1-08, design 6.1).</summary>
    internal static class RaceCodecCells
    {
        internal delegate bool Read(ConfigNode node, out string reason);

        /// <summary>Every required key: absent is <c>missing</c>, blank is <c>missing</c>.</summary>
        internal static void RequiredKeys(Read read, Func<ConfigNode> build, params string[] keys)
        {
            string reason;
            Assert.False(read(null, out reason));
            Assert.Equal("no-node", reason);
            Assert.True(read(build(), out reason), reason);
            Assert.Null(reason);
            foreach (string key in keys)
            {
                ConfigNode node = build();
                node.RemoveValue(key);
                Assert.False(read(node, out reason), key);
                Assert.Equal("missing:" + key, reason);
                node.AddValue(key, " ");
                Assert.False(read(node, out reason), key);
                Assert.Equal("missing:" + key, reason);
            }
        }

        internal static string With(Read read, ConfigNode node, string key, string value)
        {
            node.SetValue(key, value, true);
            string reason;
            bool ok = read(node, out reason);
            Assert.Equal(ok, reason == null);
            return reason;
        }

        internal static void InGerman(Action body)
        {
            CultureInfo before = Thread.CurrentThread.CurrentCulture;
            try
            {
                Thread.CurrentThread.CurrentCulture = new CultureInfo("de-DE");
                body();
            }
            finally
            {
                Thread.CurrentThread.CurrentCulture = before;
            }
        }
    }

    /// <summary><c>race.cfg</c>.</summary>
    public class RaceManifestCodecTests
    {
        private static bool Read(ConfigNode node, out string reason)
        {
            RaceManifest m;
            bool ok = RaceManifestCodec.TryReadRace(node, out m, out reason);
            Assert.Equal(ok, m != null);
            return ok;
        }

        private static RaceManifest Manifest(ConfigNode node)
        {
            RaceManifest m;
            string reason;
            Assert.True(RaceManifestCodec.TryReadRace(node, out m, out reason), reason);
            return m;
        }

        [Fact]
        public void EveryField_InEveryCulture()
        {
            RaceCodecCells.InGerman(() =>
            {
                ConfigNode node = InMemoryRaceFolder.RaceCfg();
                node.AddValue("endRealTime", "2027-01-31T20:00:00Z");
                node.AddValue("parsekVersion", "1.0.6");
                node.AddNode("MOD_LIST").AddValue("mod", "Parsek");
                RaceManifest m = Manifest(node);
                Assert.Equal(1, m.RaceFormat);
                Assert.Equal(InMemoryRaceFolder.RaceId, m.RaceId);
                Assert.Equal("Mun or Bust", m.Name);
                Assert.Equal(new DateTime(2026, 12, 22, 18, 30, 5, DateTimeKind.Utc), m.CreatedRealTime);
                Assert.Equal("CAREER", m.GameMode);
                Assert.Equal("Normal", m.Difficulty.GetValue("preset"));
                Assert.Equal("d1g35t", m.DifficultyDigest);
                Assert.Equal("standard-1", m.LadderId);
                Assert.Equal("SECOND", m.DateUnit);
                Assert.Equal("KERBIN", m.Calendar);
                Assert.True(m.AlternateSites);
                Assert.Equal(new DateTime(2027, 1, 31, 20, 0, 0, DateTimeKind.Utc), m.EndRealTime);
                Assert.False(m.NoRetakes);
                Assert.Equal("kerbin-equator-1", m.SiteTableId);
                Assert.Equal("1.0.6", m.ParsekVersion);
                Assert.Equal("Parsek", m.ModList.GetValue("mod"));
            });
        }

        [Fact]
        public void TheOptionalKeys_MayBeAbsent()
        {
            RaceManifest m = Manifest(InMemoryRaceFolder.RaceCfg());
            Assert.Null(m.EndRealTime);
            Assert.Null(m.ParsekVersion);
            Assert.Null(m.ModList);
            Assert.Null(m.ContentTableId);
            Assert.True(m.AllowUnscoredPlay);
        }

        [Fact]
        public void EveryRequiredKey()
        {
            RaceCodecCells.RequiredKeys(Read, () => InMemoryRaceFolder.RaceCfg(),
                "raceFormat", "raceId", "name", "createdRealTime", "gameMode", "difficultyDigest", "ladderId",
                "dateUnit", "calendar", "alternateSites", "noRetakes", "siteTableId");
            ConfigNode node = InMemoryRaceFolder.RaceCfg();
            node.RemoveNode("DIFFICULTY");
            string reason;
            Assert.False(Read(node, out reason));
            Assert.Equal("missing:DIFFICULTY", reason);
            node = InMemoryRaceFolder.RaceCfg();
            node.RemoveNode("PART_SETS");
            Assert.False(Read(node, out reason));
            Assert.Equal("missing:PART_SETS", reason);
        }

        /// <summary>The Join page has a line for each, and a made-up file could have thousands.</summary>
        [Fact]
        public void APartSetNamedTwice_IsOne()
        {
            ConfigNode node = InMemoryRaceFolder.RaceCfg();
            ConfigNode sets = node.GetNode("PART_SETS");
            for (int i = 0; i < 1000; i++)
                sets.AddValue("SET", i % 2 == 0 ? "making-history" : "of-a-newer-build");
            Assert.Equal(new[] { "making-history", "of-a-newer-build" }, Manifest(node).PartSets);
        }

        [Theory]
        [InlineData("raceFormat", "2", "format-newer")]
        [InlineData("raceFormat", "0", "format-older")]
        [InlineData("raceFormat", "1,0", "bad-value:raceFormat")]
        [InlineData("raceId", "race_../../x", "bad-value:raceId")]
        [InlineData("name", "a name of more than sixty-four characters, which no box here lets you type", "bad-value:name")]
        [InlineData("createdRealTime", "22.12.2026 18:30", "bad-value:createdRealTime")]
        [InlineData("endRealTime", "soon", "bad-value:endRealTime")]
        [InlineData("gameMode", "MISSION", "bad-value:gameMode")]
        [InlineData("alternateSites", "yes", "bad-value:alternateSites")]
        [InlineData("noRetakes", "1", "bad-value:noRetakes")]
        [InlineData("allowUnscoredPlay", "1", "bad-value:allowUnscoredPlay")]
        public void BadValues(string key, string value, string reason)
        {
            Assert.Equal(reason, RaceCodecCells.With(Read, InMemoryRaceFolder.RaceCfg(), key, value));
        }

        [Fact]
        public void ANewerFormat_IsSaidFirst_WhateverElseTheFileHolds()
        {
            var node = new ConfigNode();
            node.AddValue("raceFormat", "2");
            string reason;
            Assert.False(Read(node, out reason));
            Assert.Equal("format-newer", reason);
        }

        [Fact]
        public void UnknownKeysAndNodes_AreIgnored()
        {
            ConfigNode node = InMemoryRaceFolder.RaceCfg();
            node.AddValue("somethingNew", "x");
            node.AddNode("SOMETHING_NEW").AddValue("raceId", "y");
            Assert.Equal(InMemoryRaceFolder.RaceId, Manifest(node).RaceId);
        }
    }

    /// <summary><c>player.cfg</c>.</summary>
    public class PlayerManifestCodecTests
    {
        private static bool Read(ConfigNode node, out string reason)
        {
            PlayerManifest p;
            bool ok = RaceManifestCodec.TryReadPlayer(node, out p, out reason);
            Assert.Equal(ok, p != null);
            return ok;
        }

        [Fact]
        public void EveryField_InEveryCulture()
        {
            RaceCodecCells.InGerman(() =>
            {
                ConfigNode node = InMemoryRaceFolder.PlayerCfg(name: "Vera, 2");
                node.AddValue("somethingNew", "x");
                node.AddNode("SOMETHING_NEW");
                PlayerManifest p;
                string reason;
                Assert.True(RaceManifestCodec.TryReadPlayer(node, out p, out reason), reason);
                Assert.Null(p.RaceId);
                Assert.Equal(InMemoryRaceFolder.LocalPlayerId, p.PlayerId);
                Assert.Equal("Vera, 2", p.DisplayName);
                Assert.Equal(1, p.Look);
                Assert.Equal(2, p.SiteSlot);
                Assert.Equal(new DateTime(2026, 12, 22, 18, 31, 0, DateTimeKind.Utc), p.JoinedRealTime);
                Assert.Equal(DateTimeKind.Utc, p.JoinedRealTime.Kind);
            });
        }

        // A file written before the limit was eight is cut where it is read, never refused.
        [Theory]
        [InlineData("Anastasi", "Anastasi")]
        [InlineData("Anastasia", "Anastasi")]
        [InlineData("Ana Mar Balan", "Ana Mar")]
        [InlineData("Raketen\ud83d\ude80", "Raketen")]
        [InlineData("Rakete\ud83d\ude80n", "Rakete\ud83d\ude80")]
        [InlineData("a name of more than sixty-four characters, which no box here ever let anybody type", "a name o")]
        public void ALongName_IsCut_InEveryFile(string written, string read)
        {
            string reason;
            PlayerManifest player;
            Assert.True(RaceManifestCodec.TryReadPlayer(InMemoryRaceFolder.PlayerCfg(name: written), out player, out reason), reason);
            Assert.Equal(read, player.DisplayName);
            RaceLocal local;
            Assert.True(RaceManifestCodec.TryReadLocal(InMemoryRaceFolder.LocalCfg(name: written), out local, out reason), reason);
            Assert.Equal(read, local.DisplayName);
            // The next save of the player's own file has the short one.
            Assert.Equal(read, RaceManifestCodec.WriteLocal(local, InMemoryRaceFolder.LocalCfg(name: written)).GetValue("displayName"));
        }

        [Fact]
        public void EveryRequiredKey()
        {
            RaceCodecCells.RequiredKeys(Read, () => InMemoryRaceFolder.PlayerCfg(),
                "raceFormat", "playerId", "displayName", "look", "siteSlot", "joinedRealTime");
        }

        [Fact]
        public void TheSuitIsWrittenOnlyWhereItIsNotTheColorsOwn()
        {
            string reason;
            PlayerManifest player;
            Assert.True(RaceManifestCodec.TryReadPlayer(InMemoryRaceFolder.PlayerCfg(look: 2), out player, out reason), reason);
            Assert.Equal(2, player.Suit);
            Assert.False(RaceManifestCodec.WritePlayer(player).HasValue("suit"));
            // Another color does not change the suit.
            ConfigNode moved = RaceManifestCodec.WritePlayer(player.AsNow("Vera", 0, 1, false, false));
            Assert.Equal("0", moved.GetValue("look"));
            Assert.Equal("2", moved.GetValue("suit"));
            Assert.True(RaceManifestCodec.TryReadPlayer(moved, out player, out reason), reason);
            Assert.Equal(2, player.Suit);
        }

        [Theory]
        [InlineData("raceFormat", "2", "format-newer")]
        [InlineData("kind", "HUMAN", null)]
        [InlineData("kind", "", null)]
        [InlineData("kind", "COMPUTER", "kind-unsupported")]
        [InlineData("raceId", "race_0123456789abcdef0123456789abcdef", null)]
        [InlineData("raceId", "", null)]
        [InlineData("raceId", "race_1", "bad-value:raceId")]
        [InlineData("playerId", "p_FEDCBA9876543210FEDCBA9876543210", "bad-value:playerId")]
        [InlineData("look", "3", null)]
        [InlineData("look", "4", "bad-value:look")]
        [InlineData("look", "-1", "bad-value:look")]
        [InlineData("suit", "", null)]
        [InlineData("suit", "3", null)]
        [InlineData("suit", "4", "bad-value:suit")]
        [InlineData("siteSlot", "3", null)]
        [InlineData("siteSlot", "4", "bad-value:siteSlot")]
        [InlineData("siteSlot", "-1", "bad-value:siteSlot")]
        [InlineData("joinedRealTime", "2026-12-22T18:31:00", "bad-value:joinedRealTime")]
        public void Values(string key, string value, string reason)
        {
            Assert.Equal(reason, RaceCodecCells.With(Read, InMemoryRaceFolder.PlayerCfg(), key, value));
        }
    }

    /// <summary><c>local.cfg</c>.</summary>
    public class RaceLocalCodecTests
    {
        private static bool Read(ConfigNode node, out string reason)
        {
            RaceLocal l;
            bool ok = RaceManifestCodec.TryReadLocal(node, out l, out reason);
            Assert.Equal(ok, l != null);
            return ok;
        }

        private static RaceLocal Local(ConfigNode node)
        {
            RaceLocal l;
            string reason;
            Assert.True(RaceManifestCodec.TryReadLocal(node, out l, out reason), reason);
            return l;
        }

        [Fact]
        public void TheOptionalKeys_AbsentThenPresent()
        {
            ConfigNode node = InMemoryRaceFolder.LocalCfg(sharedFolder: null);
            RaceLocal l = Local(node);
            Assert.Equal("Vera", l.DisplayName);
            Assert.Equal(1, l.Look);
            Assert.Null(l.SharedFolderPath);
            Assert.Null(l.LastSyncRealTime);
            Assert.Null(l.LastStandingDigest);
            Assert.Null(l.FirstImportDone);
            Assert.Null(l.SaveFolder);
            Assert.Null(l.Show);

            node.AddValue("sharedFolderPath", "D:\\Sync\\Mun or Bust");
            node.AddValue("lastSyncRealTime", "2026-12-22T19:00:00Z");
            node.AddValue("lastStandingDigest", "abc");
            node.AddValue("firstImportDone", "False");
            node.AddValue("saveFolder", "Mun or Bust 2");
            node.AddNode("SHOW").AddValue("flags", "True");
            node.AddNode("SOMETHING_NEW");
            l = Local(node);
            Assert.Equal("D:\\Sync\\Mun or Bust", l.SharedFolderPath);
            Assert.Equal("2026-12-22T19:00:00Z", l.LastSyncRealTime);
            Assert.Equal("abc", l.LastStandingDigest);
            Assert.False(l.FirstImportDone);
            Assert.Equal("Mun or Bust 2", l.SaveFolder);
            Assert.Equal("Mun or Bust 2", RaceManifestCodec.WriteLocal(l).GetValue("saveFolder"));
            Assert.Equal("True", l.Show.GetValue("flags"));
        }

        [Theory]
        [InlineData("p_fedcba9876543210fedcba9876543210", "3", 3)]
        [InlineData("p_fedcba9876543210fedcba9876543210", "4", -1)]
        [InlineData("p_fedcba9876543210fedcba9876543210", "x", -1)]
        [InlineData("p_0edcba9876543210fedcba9876543210", "3", -1)]
        [InlineData(null, "3", -1)]
        [InlineData("p_fedcba9876543210fedcba9876543210", null, -1)]
        public void TheSiteHeMovedTo(string player, string slot, int read)
        {
            ConfigNode node = InMemoryRaceFolder.LocalCfg(), moved = node.AddNode("MOVED");
            if (player != null)
                moved.AddValue("playerId", player);
            if (slot != null)
                moved.AddValue("siteSlot", slot);
            Assert.Equal(read, RaceManifestCodec.ReadMovedSlot(Local(node).Moved, "p_fedcba9876543210fedcba9876543210"));
            // Whatever it says, no change of another setting takes it away.
            ConfigNode written = RaceManifestCodec.WriteLocal(Local(node).Copy()), again = RaceManifestCodec.WriteLocal(Local(node), node);
            Assert.Equal(moved.ToString(), Assert.Single(written.GetNodes("MOVED")).ToString());
            Assert.Equal(moved.ToString(), Assert.Single(again.GetNodes("MOVED")).ToString());
        }

        /// <summary>A save that lost its files keeps the folder before anybody knows the name.</summary>
        [Fact]
        public void NoKeyIsRequired()
        {
            ConfigNode node = InMemoryRaceFolder.LocalCfg();
            node.RemoveValue("displayName");
            node.SetValue("look", " ");
            RaceLocal l = Local(node);
            Assert.Null(l.DisplayName);
            Assert.Equal(-1, l.Look);
            Assert.Equal("C:\\Sync\\Race", l.SharedFolderPath);
            ConfigNode written = RaceManifestCodec.WriteLocal(l);
            Assert.False(written.HasValue("displayName") || written.HasValue("look"));
            string reason;
            Assert.False(Read(null, out reason));
            Assert.Equal("no-node", reason);
        }

        [Theory]
        [InlineData("raceFormat", "1", null)]
        [InlineData("raceFormat", "2", "format-newer")]
        [InlineData("look", "4", "bad-value:look")]
        [InlineData("lastSyncRealTime", "yesterday", "bad-value:lastSyncRealTime")]
        [InlineData("firstImportDone", "maybe", "bad-value:firstImportDone")]
        public void Values(string key, string value, string reason)
        {
            Assert.Equal(reason, RaceCodecCells.With(Read, InMemoryRaceFolder.LocalCfg(), key, value));
        }
    }

    /// <summary>The one stamp format (design 6.5).</summary>
    public class RaceTimestampTests
    {
        [Fact]
        public void Parses_ToUtc_InEveryCulture()
        {
            RaceCodecCells.InGerman(() =>
            {
                DateTime utc;
                Assert.True(RaceTimestamp.TryParse("2026-02-28T23:59:58Z", out utc));
                Assert.Equal(new DateTime(2026, 2, 28, 23, 59, 58), utc);
                Assert.Equal(DateTimeKind.Utc, utc.Kind);
            });
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("2026-12-22T18:30:05")]
        [InlineData("2026-12-22 18:30:05Z")]
        [InlineData("2026-12-22T18:30:05.5Z")]
        [InlineData("2026-12-22T18:30:05+01:00")]
        [InlineData("2026-12-22T18:30:05z")]
        [InlineData(" 2026-12-22T18:30:05Z")]
        [InlineData("2026-13-22T18:30:05Z")]
        [InlineData("2026-02-29T18:30:05Z")]
        [InlineData("2026-12-22T24:00:00Z")]
        [InlineData("99999-12-22T18:30:5Z")]
        public void AnythingElse_IsRefused(string text)
        {
            DateTime utc;
            Assert.False(RaceTimestamp.TryParse(text, out utc));
            Assert.Equal(default(DateTime), utc);
        }
    }

    /// <summary>The two ids and the path rules in front of every race file access.</summary>
    public class RaceIdsTests
    {
        [Fact]
        public void TheTwoShapes()
        {
            Assert.True(RaceIds.IsRaceId(InMemoryRaceFolder.RaceId));
            Assert.True(RaceIds.IsPlayerId(InMemoryRaceFolder.LocalPlayerId));
            Assert.False(RaceIds.IsRaceId(InMemoryRaceFolder.LocalPlayerId));
            Assert.False(RaceIds.IsPlayerId(InMemoryRaceFolder.RaceId));
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("p_")]
        [InlineData("p_fedcba9876543210fedcba987654321")]
        [InlineData("p_fedcba9876543210fedcba98765432100")]
        [InlineData("P_fedcba9876543210fedcba9876543210")]
        [InlineData("p_FEDCBA9876543210fedcba9876543210")]
        [InlineData("p_gedcba9876543210fedcba9876543210")]
        [InlineData("p_../../../../../../../../../../ab")]
        [InlineData("p_fedcba9876543210fedcba9876543210 (1)")]
        [InlineData("fedcba9876543210fedcba9876543210")]
        public void NotAPlayerId(string id)
        {
            Assert.False(RaceIds.IsPlayerId(id));
        }

        [Theory]
        [InlineData("race.cfg", true)]
        [InlineData("own/player.cfg", true)]
        [InlineData(null, false)]
        [InlineData("", false)]
        [InlineData("/etc/passwd", false)]
        [InlineData("own//player.cfg", false)]
        [InlineData("own/", false)]
        [InlineData("./race.cfg", false)]
        [InlineData("../race.cfg", false)]
        [InlineData("own/../../x", false)]
        [InlineData("own\\player.cfg", false)]
        [InlineData("C:race.cfg", false)]
        public void RelativePaths(string path, bool ok)
        {
            Assert.Equal(ok, RacePathRules.CheckRelative(path));
        }

        [Theory]
        [InlineData("C:\\Users\\Vera\\Google Drive\\Mun or Bust", true)]
        // Where Google Drive puts a folder that somebody else shared.
        [InlineData("G:\\.shortcut-targets-by-id\\1AbCdEfGhIjKlMnOpQrStUvWxYz012345\\Mun or Bust", true)]
        [InlineData("d:/Sync/Race/", true)]
        [InlineData("\\\\nas\\race", true)]
        [InlineData("/home/vera/race", true)]
        [InlineData(null, false)]
        [InlineData("", false)]
        [InlineData("Sync\\Race", false)]
        [InlineData("C:", false)]
        [InlineData("C:Sync", false)]
        [InlineData("1:\\Sync", false)]
        [InlineData("C:\\Sync\\..\\Windows", false)]
        [InlineData("C:\\Sync\\.\\x", false)]
        [InlineData("\\\\?\\C:\\Sync", false)]
        [InlineData("C:\\Sync\\a:b", false)]
        [InlineData("C:\\Sync\\{race", false)]
        [InlineData("C:\\Sync\\race}", false)]
        [InlineData("/home/{vera}/race", false)]
        public void SharedFolderLocations(string path, bool ok)
        {
            Assert.Equal(ok, RacePathRules.CheckRoot(path));
            // A folder the setup accepts must survive its own settings file.
            if (ok)
                Assert.True(RaceCfgText.TryParse(System.Text.Encoding.UTF8.GetBytes(
                    RaceManifestCodec.KeySharedFolderPath + " = " + path + "\n"), out _, out string reason), reason);
        }
    }
}
