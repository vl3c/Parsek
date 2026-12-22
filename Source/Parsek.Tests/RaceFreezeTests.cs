using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The race freeze (multiplayer R1-25): its reasons, its log, its wiring to the rewatch, and
    /// what a Mission Rewatch's copy and restore do to <c>Parsek/Race/</c>, which is why it exists.
    /// </summary>
    [Collection("Sequential")]
    public class RaceFreezeTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();
        private readonly string tempDir;
        private bool rewatching;

        public RaceFreezeTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            RaceGate.Clear(out _);
            RaceFreeze.ResetForTesting();
            RaceFreeze.Install(() => rewatching);
            tempDir = Path.Combine(Path.GetTempPath(), "parsek-race-freeze-" + Guid.NewGuid().ToString("N"));
        }

        public void Dispose()
        {
            RaceFreeze.ResetForTesting();
            RaceGate.Clear(out _);
            RewatchSession.SetStateForTesting(RewatchState.Idle, null, null);
            ParsekLog.ResetTestOverrides();
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, true);
        }

        private static void EnterRace(bool inert)
        {
            RaceGate.Apply(RaceGate.Decide(RaceLinkCodecTests.BuildLinkNode(), true, inert), out _);
            Assert.True(RaceGate.HasRaceMark);
        }

        private static string Ask()
        {
            string reason;
            bool allowed = RaceFreeze.WritesAllowed(out reason);
            Assert.Equal(allowed, reason == RaceFreeze.ReasonNone);
            return reason;
        }

        private string[] FreezeLines()
        {
            return logLines.Where(l => l.Contains("[Race] Freeze:")).ToArray();
        }

        [Theory]
        // No race mark: the main menu, where a race is created, and a single-player game.
        [InlineData(false, false, false, "none")]
        [InlineData(false, true, true, "none")]
        [InlineData(false, true, false, "inert")]
        [InlineData(true, false, false, "rewatch")]
        [InlineData(true, true, true, "rewatch")]
        [InlineData(true, true, false, "rewatch")]
        public void Decide_Table(bool rewatch, bool hasMark, bool active, string reason)
        {
            Assert.Equal(reason, RaceFreeze.Decide(rewatch, hasMark, active));
        }

        [Fact]
        public void WithNoRaceMark_WritesAreAllowed_AndNothingIsLogged()
        {
            Assert.False(RaceGate.IsRaceActive);
            Assert.Equal("none", Ask());
            // A single-player rewatch: the answer is no, but it is no race's business to log.
            rewatching = true;
            Assert.Equal("rewatch", Ask());
            rewatching = false;
            Assert.Equal("none", Ask());
            RaceFreeze.Install(null);
            Assert.Equal("none", Ask());
            Assert.Empty(logLines);
        }

        [Fact]
        public void EachChangeIsLoggedOnce_AndWritesAreAllowedAgainAfter()
        {
            EnterRace(inert: false);
            Assert.Equal("none", Ask());
            Assert.Empty(FreezeLines());

            rewatching = true;
            Assert.Equal("rewatch", Ask());
            Assert.Equal("rewatch", Ask());
            Assert.EndsWith("[Race] Freeze: on reason=rewatch", Assert.Single(FreezeLines()));

            rewatching = false;
            EnterRace(inert: true);
            Assert.Equal("inert", Ask());
            Assert.EndsWith("[Race] Freeze: on reason=inert", FreezeLines().Last());

            EnterRace(inert: false);
            Assert.Equal("none", Ask());
            Assert.Equal("none", Ask());
            Assert.Equal(3, FreezeLines().Length);
            Assert.Matches(new Regex(@"\[Race\] Freeze: off after=\d+\.\ds$"), FreezeLines().Last());
        }

        [Fact]
        public void LeavingAFrozenRaceForTheMenu_EndsTheFreeze()
        {
            EnterRace(inert: true);
            Assert.Equal("inert", Ask());
            RaceGate.Clear(out _);
            Assert.Equal("none", Ask());
            Assert.Contains("Freeze: off after=", FreezeLines().Last());
        }

        [Fact]
        public void TheRewatchAnswer_HoldsInEveryStateOfTheVisit()
        {
            // The answer ParsekRaceBoot wires in: true from Preparing, which the session enters
            // before its return point copies the save folder, until the return's load ends it.
            RewatchSession.InstallHooks();
            RaceFreeze.Install(RewatchHooks.CallIsRunning);
            foreach (RewatchState state in Enum.GetValues(typeof(RewatchState)))
            {
                RewatchSession.SetStateForTesting(state, null, null);
                Assert.Equal(state == RewatchState.Idle ? "none" : "rewatch", Ask());
            }
        }

        [Fact]
        public void TheHostWiresTheRewatch_AndTheSessionFreezesBeforeItCopies()
        {
            string boot = Source("ParsekRaceBoot.cs");
            Assert.Contains("RaceFreeze.Install(RewatchHooks.CallIsRunning);", boot);
            Assert.Equal(2, Regex.Matches(boot, @"RaceFreeze\.WritesAllowed\(out _\);").Count);

            string session = Source("RewatchSession.cs");
            int preparing = session.IndexOf("SetState(RewatchState.Preparing", StringComparison.Ordinal);
            int copy = session.IndexOf("RewatchReturnPoint.Prepare(", StringComparison.Ordinal);
            Assert.InRange(preparing, 0, copy);
        }

        private static string Source(string controllersFile)
        {
            string root = Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", ".."));
            return SourceTextCache.ReadAllText(Path.Combine(root, "Source", "Parsek", "Controllers", controllersFile));
        }

        // ------------------------------------------------------------------ what a visit does to the race files

        private static string Write(string save, string rel, string text)
        {
            string path = Path.Combine(save, rel);
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(path, text);
            return path;
        }

        [Fact]
        public void AVisit_PutsTheRaceFolderBack_SoOnlyWritesInsideItAreLost()
        {
            string save = Path.Combine(tempDir, "save");
            string point = Path.Combine(tempDir, "Rewatch", "save");
            Write(save, "persistent.sfs", "GAME { }");
            string standing = Write(save, "Parsek/Race/own/standing.cfg", "seq = 7");
            string rival = Write(save, "Parsek/Race/players/p2/standing.cfg", "seq = 3");

            var marker = new RewatchMarker
            {
                SaveFolder = "save", ProcessSessionId = "p", StartedUtcTicks = DateTime.UtcNow.Ticks,
            };
            Assert.Null(RewatchReturnPoint.Prepare(save, point, marker, () => "persistent"));
            Assert.Contains(RewatchReturnPoint.ReadMarker(point).Files, f => f.Path == "Parsek/Race/own/standing.cfg");

            // What a writer that did not ask would leave: the share number moves, a file appears.
            File.WriteAllText(standing, "seq = 8");
            string imported = Write(save, "Parsek/Race/players/p2/trees/t.cfg", "new");
            File.Delete(rival);

            Assert.True(RewatchReturnPoint.Restore(save, point, "Return restore", discardOnSuccess: false).Verified);
            Assert.Equal("seq = 7", File.ReadAllText(standing));
            Assert.Equal("seq = 3", File.ReadAllText(rival));
            Assert.False(File.Exists(imported));

            // The first writes after the return, with the return point still on disk: its marker
            // reads Restored, so the next start sweeps it and puts nothing back.
            File.WriteAllText(standing, "seq = 8");
            Assert.Equal(RewatchMarkerPhase.Restored, RewatchReturnPoint.ReadMarker(point).Phase);
            RewatchRecoveryAddon.RunRecovery(Path.Combine(tempDir, "Rewatch"), "another process", false, f => save, new List<string>());
            Assert.Equal("seq = 8", File.ReadAllText(standing));
        }
    }
}
