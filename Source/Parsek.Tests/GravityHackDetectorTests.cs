using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Parsek.Patches;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Owner ruling 2026-12-07: the stock Alt+F12 Hack Gravity cheat is refused in a Parsek
    /// game. The toggle and the slider do nothing (the factor stays 1, the toggle goes back
    /// off, one Info line and one screen message per refused attempt), any other factor write
    /// is held at 1, and a hack still active when Parsek loads is restored to 1 through the
    /// widget's own Reset. A game Parsek leaves alone (mission, scenario) keeps stock
    /// behaviour.
    /// </summary>
    [Collection("Sequential")]
    public class GravityHackDetectorTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();
        private readonly List<string> screenMessages = new List<string>();

        public GravityHackDetectorTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = false;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.ScreenMessageSinkForTesting = (msg, seconds) => screenMessages.Add(msg);
            GravityHackDetector.ResetForTesting();
            ParsekGameModeGate.ResetForTesting();
            ParsekGameModeGate.ModeOverrideForTesting = Game.Modes.CAREER;
        }

        public void Dispose()
        {
            GravityHackDetector.ResetForTesting();
            ParsekGameModeGate.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        /// <summary>
        /// Left on by a game Parsek leaves alone, the cheat would make the race loaded next refuse its Kerbin.
        /// </summary>
        [Fact]
        public void ARaceReadsKerbinWithTheCheatPutBack()
        {
            var sites = new List<string>();
            GravityHackDetector.RestoreOverrideForTesting = site =>
            {
                sites.Add(site);
                return 1;
            };
            // This host has no planets to read.
            Assert.ThrowsAny<Exception>(() => new RaceSitesWorld().ReadKerbin());
            Assert.Equal(new[] { "RaceSitesWorld.ReadKerbin" }, sites);
        }

        [Theory]
        [InlineData(1.0, false)]
        [InlineData(1.0000001, false)]
        [InlineData(0.5, true)]
        [InlineData(2.0, true)]
        [InlineData(double.NaN, false)]
        public void IsHackedFactor_IsAnyFactorAwayFromOne(double factor, bool expected)
        {
            Assert.Equal(expected, GravityHackDetector.IsHackedFactor(factor));
        }

        [Theory]
        [InlineData(true, true, true)]
        [InlineData(true, false, false)]   // turning it off is stock's own code
        [InlineData(false, true, false)]   // a game Parsek leaves alone keeps stock behaviour
        [InlineData(false, false, false)]
        public void ShouldRefuseToggle_OnlyTurningItOnInAParsekGame(bool parsekGame, bool state, bool expected)
        {
            Assert.Equal(expected, GravityHackDetector.ShouldRefuseToggle(parsekGame, state));
        }

        [Theory]
        [InlineData(true, 2.5, true)]
        [InlineData(true, 0.01, true)]
        [InlineData(true, 1.0, false)]
        [InlineData(false, 2.5, false)]
        public void ShouldRefuseSlider_OnlyOffOneInAParsekGame(bool parsekGame, double value, bool expected)
        {
            Assert.Equal(expected, GravityHackDetector.ShouldRefuseSlider(parsekGame, value));
        }

        [Theory]
        [InlineData(true, 3.0, 1.0)]
        [InlineData(true, 1.0, 1.0)]
        [InlineData(false, 3.0, 3.0)]
        public void ResolveAppliedFactor_HoldsAParsekGameAtOne(bool parsekGame, double factor, double expected)
        {
            Assert.Equal(expected, GravityHackDetector.ResolveAppliedFactor(parsekGame, factor));
        }

        [Theory]
        [InlineData(1.0, false, false)]
        [InlineData(0.3, false, true)]
        [InlineData(1.0, true, true)]
        public void ShouldRestore_AFactorOffOneOrTheHackFlag(double factor, bool hacked, bool expected)
        {
            Assert.Equal(expected, GravityHackDetector.ShouldRestore(factor, hacked));
        }

        // catches: the toggle turning the hack on in a Parsek game, or a refusal the player
        // never hears about.
        [Fact]
        public void TogglePrefix_ParsekGame_RefusesWithOneLineAndOneMessage()
        {
            Assert.False(InvokePrefix(typeof(HackGravityTogglePatch), null, true));

            Assert.Single(screenMessages);
            Assert.Equal("Hack Gravity is not available in a Parsek game: gravity stays normal", screenMessages[0]);
            var lines = logLines.Where(l => l.Contains("[INFO][GravityHack]")
                && l.Contains("Refused the Alt+F12 Hack Gravity toggle")).ToList();
            Assert.Single(lines);
            Assert.Contains("not available in a Parsek game", lines[0]);
        }

        [Fact]
        public void TogglePrefix_TurningItOff_RunsStock()
        {
            Assert.True(InvokePrefix(typeof(HackGravityTogglePatch), null, false));
            Assert.Empty(screenMessages);
        }

        [Fact]
        public void TogglePrefix_InertGame_RunsStock()
        {
            ParsekGameModeGate.ModeOverrideForTesting = Game.Modes.MISSION;
            Assert.True(InvokePrefix(typeof(HackGravityTogglePatch), null, true));
            Assert.Empty(screenMessages);
        }

        [Fact]
        public void SliderPrefix_OffOne_Refused_AtOne_RunsStock()
        {
            Assert.False(InvokePrefix(typeof(HackGravitySliderPatch), null, 2.5f));
            Assert.True(InvokePrefix(typeof(HackGravitySliderPatch), null, 1f));
            Assert.Single(screenMessages);
            Assert.Contains(logLines, l => l.Contains("[INFO][GravityHack]")
                && l.Contains("Refused the Alt+F12 Hack Gravity slider (requested factor=2.5)"));

            ParsekGameModeGate.ModeOverrideForTesting = Game.Modes.SCENARIO;
            Assert.True(InvokePrefix(typeof(HackGravitySliderPatch), null, 2.5f));
            Assert.Single(screenMessages);
        }

        // catches: a factor write from outside the widget's controls hacking gravity anyway.
        [Fact]
        public void SetGravityFactorPrefix_HoldsAParsekGameAtOne()
        {
            MethodInfo prefix = typeof(HackGravityPatch).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            var args = new object[] { 4.0 };
            prefix.Invoke(null, args);
            Assert.Equal(1.0, (double)args[0]);
            Assert.Contains(logLines, l => l.Contains("[INFO][GravityHack]")
                && l.Contains("Held a Hack Gravity factor write at 1 (requested factor=4)"));
            Assert.Empty(screenMessages);

            ParsekGameModeGate.ModeOverrideForTesting = Game.Modes.MISSION_BUILDER;
            args = new object[] { 4.0 };
            prefix.Invoke(null, args);
            Assert.Equal(4.0, (double)args[0]);
        }

        [Fact]
        public void RestoreActiveHack_Headless_RestoresNothing_AndTheSeamAnswers()
        {
            Assert.Equal(0, GravityHackDetector.RestoreActiveHack("test"));
            GravityHackDetector.RestoreOverrideForTesting = site => site == "test" ? 1 : 0;
            Assert.Equal(1, GravityHackDetector.RestoreActiveHack("test"));
        }

        [Fact]
        public void RestoredLine_NamesTheFactorAndTheRule()
        {
            string line = GravityHackDetector.FormatRestoredLine("ParsekScenario.OnAwake", 0.25, true);
            Assert.Equal("Gravity hack was active when Parsek loaded (ParsekScenario.OnAwake): factor=0.25 hacked=true"
                + " - restored to factor 1 through the widget's Reset and toggle"
                + " (the hack is not available in a Parsek game)", line);
        }

        [Fact]
        public void Patches_ResolveTheirStockTargets()
        {
            Type widget = typeof(KSP.UI.Screens.DebugToolbar.Screens.Cheats.HackGravity);
            BindingFlags f = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
            Assert.NotNull(widget.GetMethod("SetGravityFactor", f));
            Assert.NotNull(widget.GetMethod("OnToggleChanged", f));
            Assert.NotNull(widget.GetMethod("OnSliderChanged", f));
            Assert.NotNull(widget.GetMethod("OnResetClick", f));
            Assert.NotNull(widget.GetMethod("SetHack", f));
            Assert.NotNull(widget.GetField("hacked", f));
        }

        // catches: the load-time restore no longer reached (OnAwake runs only inside KSP).
        [Fact]
        public void Wiring_TheScenarioRestoresAHackBehindTheGate()
        {
            string path = Path.GetFullPath(Path.Combine(
                AppDomain.CurrentDomain.BaseDirectory,
                "..", "..", "..", "..", "..", "Source", "Parsek", "Controllers", "ParsekScenario.cs"));
            string source = SourceScanText.StripCSharpComments(SourceScanText.ReadSourceText(path));
            int awake = source.IndexOf("public override void OnAwake()", StringComparison.Ordinal);
            int gate = source.IndexOf("if (!ParsekGameModeGate.CheckInert(\"ParsekScenario.OnAwake\"))", awake, StringComparison.Ordinal);
            int restore = source.IndexOf("GravityHackDetector.RestoreActiveHack(\"ParsekScenario.OnAwake\");", awake, StringComparison.Ordinal);
            Assert.True(awake >= 0 && gate > awake && restore > gate, "OnAwake no longer restores a gravity hack behind the gate");
        }

        private static bool InvokePrefix(Type patch, object instance, object value)
        {
            MethodInfo prefix = patch.GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            return (bool)prefix.Invoke(null, new[] { instance, value });
        }
    
        // ---------------------------------------------------------------- other paths
        // (todo CHEAT-PHYSICS-GRAVITY-UNDETECTED)

        [Fact]
        public void FindGravityChanges_NamesEveryChangedBodyAndTheConstant()
        {
            var bodies = new List<GravityHackDetector.BodyGravity>
            {
                new GravityHackDetector.BodyGravity("Kerbin", 1.0, 1.0),
                new GravityHackDetector.BodyGravity("Mun", 0.083, 0.166),
                new GravityHackDetector.BodyGravity("Minmus", 0.05 * (1 + 1e-9), 0.05),
                new GravityHackDetector.BodyGravity("Ghost", 0.5, double.NaN),
                new GravityHackDetector.BodyGravity("Zero", 0.5, 0.0),
            };

            List<string> changes = GravityHackDetector.FindGravityChanges(bodies, 9.80665 * 2, out int unmatched);

            Assert.Equal(new[] { "Mun x0.5", "g0 x2" }, changes.ToArray());
            Assert.Equal(2, unmatched);
            Assert.Empty(GravityHackDetector.FindGravityChanges(null,
                GravityHackDetector.StockGravitationalAcceleration, out _));
        }

        [Fact]
        public void CheckBodyGravity_ChangedBody_WarnsOncePerChange_AndPutsNothingBack()
        {
            var reading = new GravityHackDetector.GravityReading();
            reading.Bodies.Add(new GravityHackDetector.BodyGravity("Kerbin", 0.5, 1.0));
            GravityHackDetector.BodyGravityReaderForTesting = () => reading;

            Assert.Equal(1, GravityHackDetector.CheckBodyGravity("recording-start"));
            Assert.Equal(1, GravityHackDetector.CheckBodyGravity("recording-start"));

            var warns = logLines.FindAll(l => l.Contains("[WARN][GravityHack]")
                && l.Contains("Gravity differs from the stock planetary system at recording-start: Kerbin x0.5"));
            Assert.Single(warns);
            Assert.Equal(0.5, reading.Bodies[0].LiveGeeASL);
            Assert.Empty(screenMessages);
        }

        [Fact]
        public void CheckBodyGravity_StockGravity_VerboseOnly()
        {
            var reading = new GravityHackDetector.GravityReading();
            reading.Bodies.Add(new GravityHackDetector.BodyGravity("Kerbin", 1.0, 1.0));
            GravityHackDetector.BodyGravityReaderForTesting = () => reading;
            ParsekLog.VerboseOverrideForTesting = true;

            Assert.Equal(0, GravityHackDetector.CheckBodyGravity("recording-start"));

            Assert.DoesNotContain(logLines, l => l.Contains("[WARN]"));
            Assert.Contains(logLines, l => l.Contains("[GravityHack]") && l.Contains("1 bodies match the prefab"));
        }

        [Fact]
        public void CheckBodyGravity_HeadlessRead_SkipsQuietly()
        {
            Assert.Equal(0, GravityHackDetector.CheckBodyGravity("recording-start"));
            Assert.DoesNotContain(logLines, l => l.Contains("[WARN]"));
        }

        [Fact]
        public void StartRecording_ChecksBodyGravity()
        {
            string src = FarWatchSource.Strip(FarWatchSource.Read("Recording", "FlightRecorder.StartRecording.cs"));
            string start = FarWatchSource.Body(src, "public void StartRecording(bool isPromotion = false");
            // An unconditional statement of its own, not behind a guard.
            Assert.Matches(@"[;{}]\s*GravityHackDetector\.CheckBodyGravity\(", start);
        }
}
}
