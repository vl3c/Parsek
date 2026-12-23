using System;
using System.Collections.Generic;
using Parsek.Tests.Generators;
using Xunit;
using static Parsek.Tests.Generators.InMemoryRaceFolder;

namespace Parsek.Tests
{
    /// <summary>What a player changes in a running race (<see cref="RacePlayerSettings"/>; multiplayer T-12).</summary>
    [Collection("Sequential")]
    public class RacePlayerSettingsTests : IDisposable
    {
        private const string NewPath = "D:\\Moved\\Race";

        private readonly List<string> log = new List<string>();
        private readonly InMemoryRaceFolder own;
        private readonly InMemoryRaceFolder shared = new InMemoryRaceFolder().With("race.cfg", RaceCfg());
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

        private string Set(string typed, RaceSession to = null)
        {
            string reason;
            bool ok = RacePlayerSettings.TrySetFolder(to ?? session, typed, own, path =>
            {
                opened = path;
                return shared;
            }, out reason);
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
        }

        [Fact]
        public void NoNameAnywhere_CannotBeWritten()
        {
            own.Files.Remove("local.cfg");
            Assert.StartsWith("file-not-readable local.cfg:", Set(NewPath, RaceSession.Open(RaceSessionTests.Link(), own)));
            Assert.False(own.Files.ContainsKey("local.cfg"));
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
            Assert.Equal("other-race", Set(NewPath));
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
    }
}
