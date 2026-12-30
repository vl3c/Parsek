using System;
using System.Collections.Generic;
using Parsek.Tests.Generators;
using Parsek.Tests.Race.Sim;
using Xunit;
using static Parsek.Tests.Generators.InMemoryRaceFolder;

namespace Parsek.Tests
{
    /// <summary>What a player changes in a running race (<see cref="RacePlayerSettings"/>; multiplayer T-12, R1-18).</summary>
    [Collection("Sequential")]
    public class RacePlayerSettingsTests : IDisposable
    {
        private const string NewPath = "D:\\Moved\\Race";

        private readonly List<string> log = new List<string>();
        private readonly InMemoryRaceFolder own;
        private readonly InMemoryRaceFolder shared = new InMemoryRaceFolder().With("race.cfg", RaceCfg()).WithPlayer(PlayerCfg());
        private readonly RaceSession session;
        private readonly byte[] before;
        private string opened;

        public RacePlayerSettingsTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = log.Add;
            RaceGate.Clear(out _);
            RaceFreeze.ResetForTesting();
            ConfigNode local = LocalCfg();
            local.AddValue("lastSyncRealTime", "2026-12-22T19:00:00Z");
            local.AddValue("firstImportDone", "True");
            own = new InMemoryRaceFolder().With("local.cfg", local).With("race.cfg", RaceCfg());
            session = RaceSession.Open(RaceSessionTests.Link(), own);
            before = own.Files["local.cfg"];
        }

        public void Dispose()
        {
            RaceFreeze.ResetForTesting();
            ParsekLog.ResetTestOverrides();
        }

        private IRaceSharedFolder Open(string path)
        {
            opened = path;
            return shared;
        }

        private string Set(string typed, RaceSession to = null, bool moveHere = false)
        {
            string reason;
            bool ok = RacePlayerSettings.TrySetFolder(to ?? session, typed, moveHere, own, Open, out reason);
            Assert.Equal(ok, reason == null);
            // A path holds the player's PC user name.
            Assert.DoesNotContain(log, l => l.Contains("Moved"));
            return reason;
        }

        [Fact]
        public void TheSameRaceInAnotherFolder()
        {
            Assert.Null(Set(" " + NewPath + " "));
            Assert.Equal(NewPath, opened);
            Assert.Equal(NewPath, session.Local.SharedFolderPath);
            Assert.True(session.HasFolder);
            Assert.Equal(new[] { "local.cfg" }, own.Writes);
            Assert.Empty(shared.Writes);
            Assert.Contains(log, l => l.Contains("[Race] Folder changed: before=set case=same-race"));

            // What the next scene reads: the new folder, and everything else as it was.
            RaceSession next = RaceSession.Open(RaceSessionTests.Link(), own);
            Assert.Equal(NewPath, next.Local.SharedFolderPath);
            Assert.Equal("Vera", next.DisplayName);
            Assert.Equal(1, next.Look);
            Assert.Equal("2026-12-22T19:00:00Z", next.Local.LastSyncRealTime);
            Assert.True(next.Local.FirstImportDone);
        }

        // catches: the line and Sync now going on about the folder that the scene began with.
        [Fact]
        public void ANewFolder_IsSharedInFromTheNextScene_AndSyncNowSaysSo()
        {
            var memory = new SyncMemory();
            Action<RaceSession> start = s => s.StartSync(new FakePublicState(memory.Files),
                new FakeRaceTransport(new FakeSyncedStore(SimSchedule.FromSeed(1)), "pc", own), memory, null, default(StandingGame), false, false, null);
            Assert.False(session.FolderWaitsForNextScene);
            start(session);
            Assert.False(session.FolderWaitsForNextScene);
            Assert.Null(SettingsRaceSection.WhyGreyed(session, SettingsRaceButton.SyncNow));
            Assert.Null(Set("C:\\Sync\\Race"));
            Assert.False(session.FolderWaitsForNextScene);
            Assert.Null(Set(NewPath));
            Assert.True(session.FolderWaitsForNextScene);
            Assert.Equal(RaceSettingsText.NextScene, SettingsRaceSection.WhyGreyed(session, SettingsRaceButton.SyncNow));
            Assert.Null(SettingsRaceSection.WhyGreyed(session, SettingsRaceButton.ChangePlayer));
            RaceSession next = RaceSession.Open(RaceSessionTests.Link(), own);
            start(next);
            Assert.False(next.FolderWaitsForNextScene);
        }

        [Fact]
        public void TheSamePathAgain_IsNoChange()
        {
            Assert.Null(Set("C:\\Sync\\Race"));
            Assert.Equal(new[] { "local.cfg" }, own.Writes);
            Assert.Contains(log, l => l.Contains("[Race] Folder kept: same path case=same-race"));
            Assert.DoesNotContain(log, l => l.Contains("Folder changed"));
        }

        [Fact]
        public void APlayerWhoLostHisSettings_NamesTheFolderAgain()
        {
            own.Files.Remove("local.cfg");
            own.With("own/player.cfg", PlayerCfg());
            RaceSession bare = RaceSession.Open(RaceSessionTests.Link(), own);
            Assert.False(bare.HasFolder);
            Assert.Null(Set(NewPath, bare));
            Assert.True(bare.HasFolder);
            Assert.Contains(log, l => l.Contains("Folder changed: before=missing"));
            RaceSession next = RaceSession.Open(RaceSessionTests.Link(), own);
            Assert.Equal("Vera", next.Local.DisplayName);
            Assert.Equal(1, next.Local.Look);
            // They may have shared before: an own mirror that is empty waits for the folder.
            Assert.Equal(RaceSync.DigestNotKnown, next.Local.LastStandingDigest);
        }

        [Fact]
        public void BothFilesLost_TheFolderKnowsThePlayer()
        {
            own.Files.Remove("local.cfg");
            RaceSession bare = RaceSession.Open(RaceSessionTests.Link(), own);
            Assert.Null(bare.DisplayName);
            Assert.Null(Set(NewPath, bare));
            Assert.Equal("Vera", bare.DisplayName);
            Assert.Equal(1, bare.Look);
            Assert.Contains(log, l => l.Contains("name and look not known here, join record=read"));
            RaceSession next = RaceSession.Open(RaceSessionTests.Link(), own);
            Assert.Equal("Vera", next.DisplayName);
            Assert.Equal(NewPath, next.Local.SharedFolderPath);
        }

        [Fact]
        public void NoNameAnywhere_TheFolderComesFirst_ThenTheName()
        {
            own.Files.Remove("local.cfg");
            shared.Files.Remove(OwnRecord);
            RaceSession bare = RaceSession.Open(RaceSessionTests.Link(), own);
            Assert.Equal(RaceSettingsText.SetFolderFirst, SettingsRaceSection.WhyGreyed(bare, SettingsRaceButton.ChangePlayer));
            Assert.Null(Set(NewPath, bare));
            Assert.Contains(log, l => l.Contains("name and look not known here, join record=none"));
            Assert.Null(SettingsRaceSection.WhyGreyed(bare, SettingsRaceButton.ChangePlayer));

            // The folder is kept, and the next scene still asks for the name.
            RaceSession next = RaceSession.Open(RaceSessionTests.Link(), own);
            Assert.True(next.HasFolder);
            Assert.Null(next.DisplayName);
            Assert.Equal(-1, next.Look);
            Assert.Equal("look-invalid", SetPlayer("Vera", next.Look, next));
            Assert.Null(SetPlayer("Vera", 2, next));
            next = RaceSession.Open(RaceSessionTests.Link(), own);
            Assert.Equal("Vera", next.DisplayName);
            Assert.Equal(2, next.Look);
            Assert.Equal(NewPath, next.Local.SharedFolderPath);
        }

        [Fact]
        public void ASettingsFileWithoutAName_TakesItFromTheJoinRecord()
        {
            ConfigNode local = LocalCfg();
            local.RemoveValue("displayName");
            local.RemoveValue("look");
            own.With("local.cfg", local).With("own/player.cfg", PlayerCfg());
            RaceSession next = RaceSession.Open(RaceSessionTests.Link(), own);
            Assert.True(next.HasFolder);
            Assert.Equal("Vera", next.DisplayName);
            Assert.Equal(1, next.Look);
        }

        [Fact]
        public void ANewerParseksSettings_AreNotTouched()
        {
            ConfigNode newer = LocalCfg();
            newer.AddValue("raceFormat", "99");
            own.With("local.cfg", newer).With("own/player.cfg", PlayerCfg());
            byte[] bytes = own.Files["local.cfg"];
            RaceSession bare = RaceSession.Open(RaceSessionTests.Link(), own);
            Assert.False(bare.HasFolder);
            Assert.Equal("local-format-newer", Set(NewPath, bare));
            // A move puts nothing into the other folder either.
            shared.Files.Clear();
            own.With("race.cfg", RaceCfg());
            Assert.Equal("local-format-newer", Set(NewPath, bare, true));
            Assert.Empty(shared.Writes);
            shared.With("race.cfg", RaceCfg()).WithPlayer(PlayerCfg());

            // It can also have come while this session ran.
            Assert.Equal("local-format-newer", SetPlayer("Vera K", 3));
            Assert.Equal("Vera", session.DisplayName);
            Assert.Empty(own.Writes);
            Assert.Equal(bytes, own.Files["local.cfg"]);
        }

        [Fact]
        public void WhatThisBuildDoesNotKnow_Stays()
        {
            ConfigNode local = LocalCfg();
            local.AddValue("raceFormat", "1");
            local.AddValue("somethingNew", "7");
            local.AddNode("SHOW").AddValue("flags", "True");
            ConfigNode told = local.AddNode("TOLD");
            told.AddNode("ROW").AddValue("id", "Mun/Landing");
            local.AddNode("MOVED").AddValue("siteSlot", "3");
            own.With("local.cfg", local);
            // The exchange notes this after the session has read the file.
            local.AddValue("lastStandingDigest", "abc");
            RaceSession open = RaceSession.Open(RaceSessionTests.Link(), own);
            own.With("local.cfg", local);

            Assert.Null(SetPlayer("Vera K", 3, open));
            Assert.Null(Set(NewPath, open));
            ConfigNode back;
            string reason;
            Assert.True(RaceSession.TryReadNode(own, "local.cfg", out back, out reason), reason);
            Assert.Equal("Vera K", back.GetValue("displayName"));
            Assert.Equal("3", back.GetValue("look"));
            Assert.Equal(NewPath, back.GetValue("sharedFolderPath"));
            Assert.Equal("abc", back.GetValue("lastStandingDigest"));
            Assert.Equal("1", back.GetValue("raceFormat"));
            Assert.Equal("7", back.GetValue("somethingNew"));
            Assert.Equal("Mun/Landing", back.GetNode("TOLD").GetNode("ROW").GetValue("id"));
            Assert.Equal("1", back.GetValue("suit"));
            Assert.Equal(7, back.values.Count);
            Assert.Equal("3", back.GetNode("MOVED").GetValue("siteSlot"));
            Assert.Equal(3, back.nodes.Count);
        }

        [Fact]
        public void ADamagedSettingsFile_IsMadeAgain()
        {
            own.With("local.cfg", "look = 1\r\nTOLD\r\n{\r\n");
            Assert.Null(Set(NewPath));
            RaceSession next = RaceSession.Open(RaceSessionTests.Link(), own);
            Assert.Equal("Vera", next.DisplayName);
            Assert.Equal(NewPath, next.Local.SharedFolderPath);
        }

        [Fact]
        public void Refusals_LeaveTheFolderAsItWas()
        {
            Assert.Equal("folder-path-unsafe", Set("Moved"));
            Assert.Equal("folder-characters", Set("D:\\Moved {1}"));
            Assert.Equal("folder-path-too-long", Set("D:\\" + new string('m', 120)));

            shared.CannotWrite = "not-found";
            Assert.Equal("folder-missing", Set(NewPath));
            shared.CannotWrite = "io:IOException";
            Assert.Equal("folder-not-writable io:IOException", Set(NewPath));
            shared.CannotWrite = null;

            shared.With("race.cfg", RaceCfg("race_ffffffffffffffffffffffffffffffff"));
            Assert.Equal("other-race", Set(NewPath, moveHere: true));
            shared.With("race.cfg", "");
            Assert.StartsWith("race-unreadable ", Set(NewPath));
            ConfigNode newer = RaceCfg();
            newer.SetValue("raceFormat", "99");
            shared.With("race.cfg", newer);
            Assert.Equal("race-format-newer", Set(NewPath));
            shared.Files.Clear();
            Assert.Equal("folder-no-race", Set(NewPath));
            shared.With("race.cfg", RaceCfg());

            RaceFreeze.Install(() => true);
            Assert.StartsWith("race-frozen ", Set(NewPath));
            RaceFreeze.ResetForTesting();
            Assert.Empty(own.Writes);

            own.FailWriteTo = "local.cfg";
            Assert.Equal("local-not-written io:IOException", Set(NewPath));

            Assert.Equal("C:\\Sync\\Race", session.Local.SharedFolderPath);
            Assert.True(session.HasFolder);
            Assert.Equal(before, own.Files["local.cfg"]);
            Assert.DoesNotContain(log, l => l.Contains("Folder changed"));
            Assert.Contains(log, l => l.Contains("[Race] Folder change refused: reason=folder-no-race"));
        }

        // ---- a folder without the race's file

        private static readonly string OwnRecord = "players/" + LocalPlayerId + "/player.cfg";

        private RaceFolderUse Check(out string reason)
        {
            RaceFolderUse use = RacePlayerSettings.CheckFolder(session, NewPath, Open, out reason);
            Assert.Equal(use == RaceFolderUse.None, reason != null);
            Assert.Empty(shared.Writes);
            Assert.Empty(own.Writes);
            return use;
        }

        [Fact]
        public void AnEmptyFolder_TakesTheRaceOnlyWhenThePlayerSaysSo()
        {
            own.With("own/player.cfg", PlayerCfg());
            shared.Files.Clear();
            shared.With("holiday.txt", "x");
            Assert.Equal(RaceFolderUse.MoveHere, Check(out _));
            Assert.Equal("folder-no-race", Set(NewPath));
            Assert.Empty(shared.Writes);

            Assert.Null(Set(NewPath, moveHere: true));
            // The race file last: with it the folder is a race.
            Assert.Equal(new[] { OwnRecord, "race.cfg" }, shared.Writes);
            Assert.Equal(own.Files["race.cfg"], shared.Files["race.cfg"]);
            Assert.Equal(own.Files["own/player.cfg"], shared.Files[OwnRecord]);
            Assert.Equal(NewPath, session.Local.SharedFolderPath);
            Assert.Equal("ok", session.FolderSeen);
            Assert.Contains(log, l => l.Contains("[Race] Folder changed: before=set case=moved wrote=" + OwnRecord + ",race.cfg"));
        }

        private static RaceLink LinkOf(byte[] table)
        {
            ConfigNode node = RaceLinkCodecTests.BuildLinkNode();
            RaceLinkCodec.WriteContent(node, RaceGameTable.IdOf(table), true);
            RaceLink link;
            string reason;
            Assert.True(RaceLinkCodec.TryRead(node, out link, out reason), reason);
            return link;
        }

        // catches: a folder whose race file names a table nobody can get.
        [Fact]
        public void AGameWithMods_TakesItsTableAlong_BeforeTheRaceFile()
        {
            byte[] table = RaceGameTableTests.Bytes(SyntheticRaceContent.Seen(), "MechJeb2");
            RaceLink link = LinkOf(table);
            RaceContentTables.ResetGamesForTesting();
            own.With("own/player.cfg", PlayerCfg());
            RaceSession game = RaceSession.Open(link, own);
            shared.Files.Clear();
            Assert.Equal("own-files-unreadable content.cfg", Set(NewPath, game, true));
            Assert.Empty(shared.Writes);

            own.Files["content.cfg"] = table;
            Assert.Null(Set(NewPath, game, true));
            Assert.Equal(new[] { OwnRecord, "content.cfg", "race.cfg" }, shared.Writes);
            Assert.Equal(table, shared.Files["content.cfg"]);

            // Alone gone from the folder it is in, it comes back when the player names that folder again.
            shared.Files.Remove("content.cfg");
            shared.Writes.Clear();
            Assert.Null(Set(NewPath, game));
            Assert.Equal(new[] { "content.cfg" }, shared.Writes);
            RaceContentTables.ResetGamesForTesting();
        }

        // A load in a running game (F9) does not pass the check of the main menu.
        [Fact]
        public void ASessionMakesTheTableOfItsGameKnown()
        {
            byte[] table = RaceGameTableTests.Bytes(SyntheticRaceContent.Seen(), "MechJeb2");
            RaceLink link = LinkOf(table);
            RaceContentTables.ResetGamesForTesting();
            own.Files["content.cfg"] = table;
            RaceSession.Open(link, own);
            Assert.True(RaceContentTables.IsKnown(link.ContentTableId));
            RaceContentTables.ResetGamesForTesting();
        }

        [Fact]
        public void ThisPlayersOwnFolderWithoutARaceFile_GetsItBack()
        {
            shared.Files.Remove("race.cfg");
            Assert.Equal(RaceFolderUse.PutBack, Check(out _));
            Assert.Null(Set(NewPath));
            Assert.Equal(new[] { "race.cfg" }, shared.Writes);
            Assert.Contains(log, l => l.Contains("case=put-back wrote=race.cfg"));
        }

        [Fact]
        public void TheRaceWithoutThisPlayer_GetsHisJoinRecord()
        {
            shared.Files.Remove(OwnRecord);
            // Accepted also when the save has lost its own copy: the race file is what counts.
            Assert.Null(Set(NewPath));
            Assert.Empty(shared.Writes);

            own.With("own/player.cfg", PlayerCfg());
            Assert.Null(Set(NewPath));
            Assert.Equal(new[] { OwnRecord }, shared.Writes);
        }

        [Fact]
        public void PlayersWithoutARaceFile_AreNotMovedInto()
        {
            shared.Files.Clear();
            shared.WithPlayer(PlayerCfg(PlayerId('a'), "Ana", raceId: RaceId));
            string reason;
            Check(out reason);
            // This race's file is still on its way.
            Assert.Equal("folder-no-race", reason);
            shared.Files.Clear();
            shared.WithPlayer(PlayerCfg(PlayerId('a'), "Ana", raceId: "race_ffffffffffffffffffffffffffffffff"));
            Check(out reason);
            Assert.Equal("folder-has-players", reason);
            Assert.Equal("folder-has-players", Set(NewPath, moveHere: true));
            Assert.Empty(shared.Writes);
        }

        [Theory]
        [InlineData("own/player.cfg", "own-files-unreadable player.cfg")]
        [InlineData("race.cfg", "own-files-unreadable race.cfg")]
        public void ALostCopyMovesNoRace(string lost, string expected)
        {
            own.With("own/player.cfg", PlayerCfg());
            own.Files.Remove(lost);
            shared.Files.Clear();
            Assert.Equal(expected, Set(NewPath, RaceSession.Open(RaceSessionTests.Link(), own), true));
            Assert.Empty(shared.Files);
            Assert.Empty(own.Writes);
        }

        [Theory]
        [InlineData("race.cfg", null, true, "folder-not-written io:IOException")]
        [InlineData("race.cfg", null, false, "folder-not-written io:IOException left-behind")]
        [InlineData(null, "local.cfg", true, "local-not-written io:IOException")]
        public void AMoveThatFails_IsTakenBack(string failShared, string failOwn, bool undoes, string expected)
        {
            own.With("own/player.cfg", PlayerCfg());
            shared.Files.Clear();
            shared.FailWriteTo = failShared;
            shared.UndoSucceeds = undoes;
            own.FailWriteTo = failOwn;
            Assert.Equal(expected, Set(NewPath, moveHere: true));
            Assert.True(shared.Undone);
            Assert.Empty(shared.Files);
            Assert.Equal(before, own.Files["local.cfg"]);
            Assert.Equal("C:\\Sync\\Race", session.Local.SharedFolderPath);
        }

        [Fact]
        public void TheFolderIsLookedAtOnRequest()
        {
            Assert.Null(session.FolderSeen);
            RacePlayerSettings.CheckOwnFolder(session, Open);
            Assert.Equal("ok", session.FolderSeen);
            shared.CannotWrite = "not-found";
            RacePlayerSettings.CheckOwnFolder(session, Open);
            Assert.Equal("folder-missing", session.FolderSeen);
            shared.CannotWrite = null;
            shared.Files.Remove("race.cfg");
            RacePlayerSettings.CheckOwnFolder(session, Open);
            Assert.Equal("folder-no-race", session.FolderSeen);
            Assert.Empty(shared.Writes);
            Assert.Empty(own.Writes);
        }

        // ---- the name and the look

        private string SetPlayer(string name, int look, RaceSession of = null, int? suit = null)
        {
            string reason;
            of = of ?? session;
            Assert.Equal(RacePlayerSettings.TrySetPlayer(of, name, look, suit ?? Math.Max(0, of.Suit), own, Open, out reason), reason == null);
            return reason;
        }

        [Fact]
        public void ASuitAlone_AlsoOneAnotherPlayerWears()
        {
            shared.WithPlayer(PlayerCfg(PlayerId('a'), "Ana", 0, 0));
            Assert.Null(SetPlayer("Vera", 1, suit: 0));
            Assert.Equal(1, session.Look);
            Assert.Equal(0, session.Suit);
            Assert.Contains(log, l => l.Contains("look=1 to 1 suit=1 to 0"));
            Assert.Equal(0, RaceSession.Open(RaceSessionTests.Link(), own).Suit);

            // Another color later: he keeps the suit, and back in the color's own the file names none.
            Assert.Null(SetPlayer("Vera", 3));
            Assert.Equal(0, RaceSession.Open(RaceSessionTests.Link(), own).Suit);
            Assert.Null(SetPlayer("Vera", 3, suit: 3));
            RaceSession again = RaceSession.Open(RaceSessionTests.Link(), own);
            Assert.Equal(3, again.Look);
            Assert.Equal(3, again.Suit);
            Assert.Equal("look-invalid", SetPlayer("Vera", 3, suit: 4));
        }

        [Fact]
        public void ANameAndALookNobodyHas()
        {
            shared.WithPlayer(PlayerCfg(PlayerId('a'), "Ana", 0, 0));
            Assert.Null(SetPlayer(" Vera K ", 3));
            Assert.Equal("Vera K", session.DisplayName);
            Assert.Equal(3, session.Look);
            // The join record is written once, at the join.
            Assert.Empty(shared.Writes);
            Assert.Equal(new[] { "local.cfg" }, own.Writes);
            Assert.Contains(log, l => l.Contains("[Race] Look changed: name=changed look=1 to 3"));
            Assert.DoesNotContain(log, l => l.Contains("Look change") && l.Contains("Vera"));

            RaceSession next = RaceSession.Open(RaceSessionTests.Link(), own);
            Assert.Equal("Vera K", next.DisplayName);
            Assert.Equal(3, next.Look);
            Assert.Equal("C:\\Sync\\Race", next.Local.SharedFolderPath);
            Assert.True(next.Local.FirstImportDone);
        }

        [Fact]
        public void NothingNew_AsksNobody()
        {
            Assert.Null(SetPlayer("Vera", 1));
            Assert.Null(opened);
            Assert.Empty(own.Writes);
        }

        /// <summary>A name from before it was reserved: shown as it stands, and no reason to refuse a color.</summary>
        [Fact]
        public void APlayerCalledGhost_KeepsHisName_UntilHeChangesIt()
        {
            ConfigNode local = LocalCfg();
            local.SetValue("displayName", "Ghost");
            own.With("local.cfg", local);
            RaceSession open = RaceSession.Open(RaceSessionTests.Link(), own);
            Assert.Equal("Ghost", open.DisplayName);
            Assert.Null(SetPlayer("Ghost", 3, open));
            Assert.Equal(3, open.Look);
            Assert.Equal("display-name-reserved", SetPlayer("ghost", 3, open));
            Assert.Null(SetPlayer("Vera", 3, open));
            Assert.Equal("display-name-reserved", SetPlayer("Ghost", 3, open));
        }

        [Fact]
        public void NameAndLookRefusals()
        {
            shared.WithPlayer(PlayerCfg(PlayerId('a'), "Ana", 0, 0, "2026-12-22T18:00:00Z"));
            // Ana had look 0 first, so Bob is drawn in the first free one: his own Settings say so too.
            shared.WithPlayer(PlayerCfg(PlayerId('b'), "Bob", 0, 1, "2026-12-22T18:40:00Z"));
            Assert.Equal("display-name-empty", SetPlayer(" ", 1));
            Assert.Equal("display-name-too-long", SetPlayer("Anastasia", 1));
            Assert.Equal("display-name-reserved", SetPlayer("Ghost", 1));
            Assert.Equal("look-invalid", SetPlayer("Vera", 4));
            Assert.Equal("look-invalid", SetPlayer("Vera", -1));
            Assert.Equal("display-name-taken", SetPlayer("ANA", 1));
            Assert.Equal("look-taken", SetPlayer("Vera", 0));
            Assert.Equal("look-taken", SetPlayer("Vera", 2));

            shared.FailWith = "io:IOException";
            Assert.StartsWith("race-unreadable ", SetPlayer("Vera", 3));
            Assert.StartsWith("race-unreadable ", session.FolderSeen);
            shared.FailWith = null;
            RaceFreeze.Install(() => true);
            Assert.Equal("race-frozen rewatch", SetPlayer("Vera", 3));
            RaceFreeze.ResetForTesting();
            Assert.Empty(own.Writes);
            own.FailWriteTo = "local.cfg";
            Assert.Equal("local-not-written io:IOException", SetPlayer("Vera", 3));
            Assert.Equal(1, session.Look);
            Assert.Equal("Vera", session.DisplayName);
        }

        [Fact]
        public void NoFolder_NoNewLook()
        {
            own.Files.Remove("local.cfg");
            own.With("own/player.cfg", PlayerCfg());
            RaceSession bare = RaceSession.Open(RaceSessionTests.Link(), own);
            Assert.Equal("folder-path-unsafe", SetPlayer("Vera", 3, bare));
            Assert.Equal(1, bare.Look);
        }

        // --- whose flights are shown ---

        private static readonly string Rival = InMemoryRaceFolder.PlayerId('7');

        [Fact]
        public void HidingARival_IsKeptForTheNextScene()
        {
            string reason;
            Assert.True(session.Runtime.IsRivalShown(Rival));
            Assert.True(RacePlayerSettings.TrySetShown(session, Rival, false, own, out reason));
            Assert.Null(reason);
            Assert.False(session.Runtime.IsRivalShown(Rival));
            Assert.True(session.Runtime.IsRivalShown(InMemoryRaceFolder.PlayerId('8')));
            Assert.Equal(new[] { "local.cfg" }, own.Writes);
            Assert.Contains(log, l => l.Contains("[Race] Rival shown: player=" + Rival + " shown=False"));

            RaceSession next = RaceSession.Open(RaceSessionTests.Link(), own);
            Assert.False(next.Runtime.IsRivalShown(Rival));
            Assert.Equal("Vera", next.DisplayName);
            Assert.Equal("2026-12-22T19:00:00Z", next.Local.LastSyncRealTime);
            Assert.True(RacePlayerSettings.TrySetShown(next, Rival, true, own, out reason));
            Assert.True(RaceSession.Open(RaceSessionTests.Link(), own).Runtime.IsRivalShown(Rival));
        }

        [Fact]
        public void HidingARival_WhileFrozen_ChangesNothing()
        {
            RaceFreeze.Install(() => true);
            string reason;
            Assert.False(RacePlayerSettings.TrySetShown(session, Rival, false, own, out reason));
            Assert.StartsWith(RaceSetupReasons.Frozen, reason);
            Assert.True(session.Runtime.IsRivalShown(Rival));
            Assert.Same(before, own.Files["local.cfg"]);
        }

        // --- the Space Race window's way in ---

        [Fact]
        public void TheSpaceRaceWindow_IsThereInARunningRaceOnly()
        {
            Assert.False(SpaceRaceWindowUI.HasRace); // a single-player save
            RaceGate.Apply(new RaceGateDecision(RaceSessionTests.Link(), false, "race"), out _);
            Assert.False(SpaceRaceWindowUI.HasRace);
            session.Attach();
            try
            {
                Assert.True(SpaceRaceWindowUI.HasRace);
                RaceGate.Apply(new RaceGateDecision(RaceSessionTests.Link(), true, "inert"), out _);
                Assert.False(SpaceRaceWindowUI.HasRace);
            }
            finally
            {
                session.Detach();
                RaceGate.Clear(out _);
            }
            Assert.False(SpaceRaceWindowUI.HasRace);
        }

        [Fact]
        public void TheWindowNamesTheGame_AndSaysWhenItIsATestGame()
        {
            session.Manifest.Name = "<b>Mun</b>";
            string plain = SpaceRaceWindowUI.GameName(session.Manifest);
            Assert.Equal("<b>Mun</b>", plain);
            session.Manifest.TestGame = !session.Manifest.TestGame;
            Assert.Equal(plain + " - Test game", SpaceRaceWindowUI.GameName(session.Manifest));
            Assert.Equal("", SpaceRaceWindowUI.GameName(null));
        }
    }
}
