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
        [InlineData(false, false, false, false, "none")]
        [InlineData(false, false, true, true, "none")]
        [InlineData(false, false, true, false, "inert")]
        [InlineData(false, true, true, true, "return-point")]
        [InlineData(false, true, true, false, "return-point")]
        [InlineData(true, false, false, false, "rewatch")]
        [InlineData(true, false, true, true, "rewatch")]
        [InlineData(true, true, true, false, "rewatch")]
        public void Decide_Table(bool rewatch, bool returnPoint, bool hasMark, bool active, string reason)
        {
            Assert.Equal(reason, RaceFreeze.Decide(rewatch, returnPoint, hasMark, active));
        }

        [Fact]
        public void TheReturnPoint_IsReadOncePerSceneAndInARaceSaveOnly()
        {
            int reads = 0;
            bool open = true;
            RaceFreeze.InstallReturnPoint(() => { reads++; return open; });
            Assert.Equal("none", Ask());
            Assert.Equal(0, reads);

            EnterRace(inert: false);
            rewatching = true;
            Assert.Equal("rewatch", Ask());
            Assert.Equal(0, reads);

            rewatching = false;
            Assert.Equal("return-point", Ask());
            open = false;
            Assert.Equal("return-point", Ask());
            Assert.Equal(1, reads);
            Assert.EndsWith("[Race] Freeze: on reason=return-point", FreezeLines().Last());

            RaceFreeze.ForgetReturnPoint();
            Assert.Equal("none", Ask());
            Assert.Equal("none", Ask());
            Assert.Equal(2, reads);
        }

        [Fact]
        public void ARewatchHeldAtTheMenu_IsNotLoggedAsOver()
        {
            EnterRace(inert: false);
            rewatching = true;
            Assert.Equal("rewatch", Ask());
            // The save could not be put back: the session holds, and no game is loaded any more.
            RaceGate.Clear(out _);
            Assert.Equal("rewatch", Ask());
            Assert.EndsWith("[Race] Freeze: on reason=rewatch", Assert.Single(FreezeLines()));
            rewatching = false;
            Assert.Equal("none", Ask());
            Assert.Equal(2, FreezeLines().Length);
            Assert.Contains("Freeze: off after=", FreezeLines().Last());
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
            Assert.Contains("RaceFreeze.InstallReturnPoint(ReadReturnPointOpen);", boot);
            Assert.Contains("return RewatchHooks.CallReturnPointPending(HighLogic.SaveFolder);", boot);
            // At the request and after the load the return point is read again; the main menu only asks.
            Assert.Equal(3, Regex.Matches(boot, @"RaceFreeze\.WritesAllowed\(out _\);").Count);
            Assert.Equal(2, Regex.Matches(boot,
                @"RaceFreeze\.ForgetReturnPoint\(\);\s*RaceFreeze\.WritesAllowed\(out _\);").Count);

            string session = Source("RewatchSession.cs");
            Assert.Contains("RewatchHooks.InstallReturnPoint(folder => RewatchReturnPoint.WillBePutBack(", session);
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
        public void AFailedRecovery_KeepsTheRaceFrozen_UntilALaterStartPutsTheSaveBack()
        {
            string root = Path.Combine(tempDir, "Rewatch");
            string save = Path.Combine(tempDir, "save");
            string point = Path.Combine(root, "save");
            Write(save, "persistent.sfs", "GAME { }");
            string standing = Write(save, "Parsek/Race/own/standing.cfg", "seq = 7");
            RaceFreeze.InstallReturnPoint(() => RewatchReturnPoint.WillBePutBack(root, "save", save));
            EnterRace(inert: false);
            Assert.Equal("none", Ask());

            // Start A dies in the visit. In start B a folder stands where a file has to go back.
            var marker = new RewatchMarker { SaveFolder = "save", ProcessSessionId = "A", StartedUtcTicks = DateTime.UtcNow.AddSeconds(-1).Ticks };
            Assert.Null(RewatchReturnPoint.Prepare(save, point, marker, () => "persistent"));
            string blocked = Path.Combine(save, "persistent.sfs");
            File.Delete(blocked);
            Directory.CreateDirectory(blocked);
            Assert.Equal(0, RewatchRecoveryAddon.RunRecovery(root, "B", false, f => save));
            Assert.Equal(RewatchMarkerPhase.Restoring, RewatchReturnPoint.ReadMarker(point).Phase);
            RaceFreeze.ForgetReturnPoint();
            Assert.Equal("return-point", Ask());

            // What the freeze is for: start C puts the old file back over a write of start B.
            File.WriteAllText(standing, "seq = 8");
            Directory.Delete(blocked, true);
            Assert.Equal(1, RewatchRecoveryAddon.RunRecovery(root, "C", false, f => save));
            Assert.Equal("seq = 7", File.ReadAllText(standing));
            RaceFreeze.ForgetReturnPoint();
            Assert.Equal("none", Ask());
        }

        [Theory]
        [InlineData("Copying", false, false)]
        [InlineData("Ready", false, true)]
        [InlineData("Restoring", false, true)]
        [InlineData("Restored", false, false)]
        [InlineData("Skipped", false, false)]
        [InlineData("ANewerPhase", false, false)]
        // Given up, with only the note in the save folder to say so.
        [InlineData("Ready", true, false)]
        public void OnlyAReturnPointALaterStartPutsBack_Freezes(string phase, bool skipNote, bool expected)
        {
            string save = Path.Combine(tempDir, "save");
            string point = Path.Combine(tempDir, "Rewatch", "save");
            var marker = new RewatchMarker { SaveFolder = "save", ProcessSessionId = "A", StartedUtcTicks = 5, Phase = RewatchMarkerPhase.Ready };
            RewatchReturnPoint.WriteMarker(point, marker);
            string file = Path.Combine(point, RewatchReturnPoint.MarkerFileName);
            File.WriteAllText(file, File.ReadAllText(file).Replace("phase = Ready", "phase = " + phase));
            if (skipNote)
                Write(save, "Parsek/" + Path.GetFileName(RewatchReturnPoint.SkipNotePath(save, 5)), "x");
            Assert.Equal(expected, RewatchReturnPoint.WillBePutBack(Path.Combine(tempDir, "Rewatch"), "save", save));
            Assert.False(RewatchReturnPoint.WillBePutBack(Path.Combine(tempDir, "Rewatch"), "other", save));
        }

        [Theory]
        [InlineData(false)]
        // Given up while the marker could not be read: the note alone says so.
        [InlineData(true)]
        public void AMarkerAnotherProgramHolds_FreezesUnlessThePointWasGivenUp(bool givenUp)
        {
            string save = Path.Combine(tempDir, "save");
            string root = Path.Combine(tempDir, "Rewatch");
            string point = Path.Combine(root, "save");
            RewatchReturnPoint.WriteMarker(point, new RewatchMarker
            {
                SaveFolder = "save", ProcessSessionId = "A", StartedUtcTicks = 5, Phase = RewatchMarkerPhase.Ready,
            });
            if (givenUp)
                Write(save, RewatchReturnPoint.UndatedSkipNoteRelativePath, "givenUpUtcTicks=9");
            string file = Path.Combine(point, RewatchReturnPoint.MarkerFileName);
            using (new FileStream(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                Assert.Null(RewatchReturnPoint.ReadMarker(point, out bool held));
                Assert.True(held);
                Assert.Equal(!givenUp, RewatchReturnPoint.WillBePutBack(root, "save", save));
            }
            // Free but broken: the recovery restores nothing from it.
            File.WriteAllText(file, "not a marker");
            Assert.False(RewatchReturnPoint.WillBePutBack(root, "save", save));
        }

        [Fact]
        public void AVisit_PutsTheRaceFolderBack_SoOnlyWritesInsideItAreLost()
        {
            string save = Path.Combine(tempDir, "save");
            string point = Path.Combine(tempDir, "Rewatch", "save");
            Write(save, "persistent.sfs", "GAME { }");
            string standing = Write(save, "Parsek/Race/own/standing.cfg", "seq = 7");
            string rival = Write(save, "Parsek/Race/players/p2/standing.cfg", "seq = 3");

            // A file's time comes from the kernel's coarse clock, some ms behind UtcNow: a visit
            // stamped at the same moment would read a file written after it as older and leave it alone.
            var marker = new RewatchMarker
            {
                SaveFolder = "save", ProcessSessionId = "p", StartedUtcTicks = DateTime.UtcNow.AddSeconds(-1).Ticks,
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
