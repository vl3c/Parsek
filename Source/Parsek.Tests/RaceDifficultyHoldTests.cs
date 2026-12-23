using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using CommNet;
using Parsek.Tests.Generators;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The nine progression settings stay as the race was created (multiplayer R1-21, design 7.12): which
    /// they are, what sets them back and from what, and which controls are grey. Stock's window itself is
    /// proved in game (RaceDifficultyInGameTests).
    /// </summary>
    [Collection("Sequential")]
    public class RaceDifficultyHoldTests : IDisposable
    {
        private static readonly string[] Nine =
            RaceDifficultyHold.DifficultyKeys.Concat(RaceDifficultyHold.CareerKeys).Concat(RaceDifficultyHold.AdvancedKeys).ToArray();

        private readonly List<string> logLines = new List<string>();
        private readonly List<string> messages = new List<string>();

        public RaceDifficultyHoldTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.ScreenMessageSinkForTesting = (text, seconds) => messages.Add(text);
            RaceGate.Clear(out _);
        }

        public void Dispose()
        {
            RaceGate.Clear(out _);
            ParsekLog.ResetTestOverrides();
        }

        /// <summary>A game's settings at their defaults; stock's <c>GameParameters</c> itself needs the game.</summary>
        private sealed class Settings
        {
            public readonly GameParameters.FlightParams Flight = new GameParameters.FlightParams();
            public readonly GameParameters.DifficultyParams Difficulty = new GameParameters.DifficultyParams();
            public readonly GameParameters.CareerParams Career = new GameParameters.CareerParams();
            public readonly GameParameters.AdvancedParams Advanced = new GameParameters.AdvancedParams();
            public readonly CommNetParams CommNet = new CommNetParams();
        }

        private static ConfigNode Read(Settings s)
        {
            return RaceInstallFacts.ReadDifficulty(s.Flight, s.Difficulty, s.Career, s.Advanced, s.CommNet);
        }

        // ParsekRaceDifficultyHold.Hold without its live reads.
        private static bool Hold(InMemoryRaceFolder folder, Settings s, bool windowClosed)
        {
            string site = windowClosed ? "difficulty-window" : "load";
            ConfigNode race = ParsekRaceDifficultyHold.ReadRace(folder, site);
            return race != null
                && ParsekRaceDifficultyHold.SetBack(race, s.Difficulty, s.Career, s.Advanced, site, windowClosed);
        }

        /// <summary>The same settings with every one of the 43 at another value.</summary>
        private static ConfigNode Changed(ConfigNode from)
        {
            var node = new ConfigNode("DIFFICULTY");
            foreach (ConfigNode.Value v in from.values)
                node.AddValue(v.name, v.value == "True" ? "False" : v.value == "False" ? "True"
                    : (float.Parse(v.value, CultureInfo.InvariantCulture) + 0.1f).ToString("R", CultureInfo.InvariantCulture));
            return node;
        }

        private static InMemoryRaceFolder Folder(ConfigNode difficulty)
        {
            ConfigNode race = InMemoryRaceFolder.RaceCfg();
            race.RemoveNodes("DIFFICULTY");
            difficulty.CopyTo(race.AddNode("DIFFICULTY"));
            return new InMemoryRaceFolder().With("race.cfg", race);
        }

        /// <summary>A race save of a race created with these settings.</summary>
        private static void EnterRace(ConfigNode difficulty, bool inert = false)
        {
            ConfigNode node = RaceLinkCodecTests.BuildLinkNode();
            node.SetValue(RaceLinkCodec.KeyDifficultyDigest, RaceDifficulty.Digest(difficulty));
            RaceGate.Apply(RaceGate.Decide(node, true, inert), out _);
            Assert.True(RaceGate.HasRaceMark);
            Assert.Equal(!inert, RaceGate.IsRaceActive);
        }

        private static Dictionary<string, string> Values(ConfigNode node)
        {
            return node.values.Cast<ConfigNode.Value>().ToDictionary(v => v.name, v => v.value);
        }

        [Fact]
        public void TheNineAreSettingsOfTheRacesList()
        {
            Assert.Equal(9, Nine.Distinct().Count());
            Assert.Empty(RaceDifficultyHold.DifficultyKeys.Except(RaceDifficulty.DifficultyKeys));
            Assert.Empty(RaceDifficultyHold.CareerKeys.Except(RaceDifficulty.CareerKeys));
            Assert.Empty(RaceDifficultyHold.AdvancedKeys.Except(RaceDifficulty.AdvancedKeys));
            // Each has an owner already: R2-08's hold and the career settings lock.
            Assert.DoesNotContain("AllowOtherLaunchSites", Nine);
            Assert.DoesNotContain("AllowNegativeCurrency", Nine);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]   // Parsek is off in the save: the settings hold all the same
        public void TheNineAreSetBack_TheOtherThirtyFourStay(bool inert)
        {
            var parameters = new Settings();
            Dictionary<string, string> before = Values(Read(parameters));
            ConfigNode race = Changed(Read(parameters));
            EnterRace(race, inert);

            RaceCodecCells.InGerman(() => Assert.True(Hold(Folder(race), parameters, false)));

            Dictionary<string, string> after = Values(Read(parameters)), wanted = Values(race);
            Assert.Equal(43, after.Count);
            foreach (string key in after.Keys)
                Assert.Equal(key + "=" + (Nine.Contains(key) ? wanted : before)[key], key + "=" + after[key]);
            string line = Assert.Single(logLines, l => l.Contains("[INFO][Race] Difficulty held: keys="));
            Assert.EndsWith(" at=load", line);
            foreach (string key in Nine)
                Assert.Contains(key + ":", line);
            Assert.Contains("FundsGainMultiplier:1,", line);
            Assert.Empty(messages);

            // Nothing is left to do, and nothing is said.
            logLines.Clear();
            Assert.False(Hold(Folder(race), parameters, true));
            Assert.Empty(logLines);
            Assert.Empty(messages);
        }

        [Fact]
        public void AChangeFoundWhenTheWindowCloses_IsToldOnce()
        {
            var parameters = new Settings();
            ConfigNode race = Read(parameters);
            EnterRace(race);
            parameters.Career.ScienceGainMultiplier = 2f;
            parameters.Advanced.ImmediateLevelUp = true;
            parameters.Difficulty.ReentryHeatScale = 0f;

            Assert.True(Hold(Folder(race), parameters, true));

            Assert.Equal(1f, parameters.Career.ScienceGainMultiplier);
            Assert.False(parameters.Advanced.ImmediateLevelUp);
            Assert.Equal(0f, parameters.Difficulty.ReentryHeatScale);
            Assert.Equal(new[] { RaceDifficultyHold.RestoredMessage }, messages);
            Assert.Contains(logLines, l => l.Contains(
                "Difficulty held: keys=ScienceGainMultiplier:2,ImmediateLevelUp:True at=difficulty-window"));
        }

        [Fact]
        public void WithoutARaceMark_NothingIsReadOrChanged()
        {
            var parameters = new Settings();
            ConfigNode race = Changed(Read(parameters));
            InMemoryRaceFolder folder = Folder(race);
            Assert.False(Hold(folder, parameters, true));
            Assert.Empty(folder.Reads);
            Assert.Equal(1f, parameters.Career.ScienceGainMultiplier);
            Assert.Empty(logLines);
            // Nor before a game is there: the live reads find none.
            Assert.False(ParsekRaceDifficultyHold.Hold(true));
        }

        [Theory]
        [InlineData("not-found")]
        [InlineData("other-race")]
        [InlineData("other-difficulty")]
        [InlineData("missing:DIFFICULTY")]
        public void ARaceFileThatIsNotThisRaces_ChangesNothing(string reason)
        {
            var parameters = new Settings();
            ConfigNode race = Read(parameters);
            EnterRace(race);
            InMemoryRaceFolder folder = Folder(race);
            if (reason == "not-found")
                folder.Files.Clear();
            else if (reason == "other-difficulty")
            {
                // Edited on this PC to be paid more.
                race.SetValue("ScienceGainMultiplier", "10");
                folder = Folder(race);
            }
            else
            {
                ConfigNode cfg = InMemoryRaceFolder.RaceCfg(reason == "other-race" ? "race_" + new string('f', 32) : InMemoryRaceFolder.RaceId);
                if (reason != "other-race")
                    cfg.RemoveNodes("DIFFICULTY");
                folder.With("race.cfg", cfg);
            }
            parameters.Career.FundsGainMultiplier = 3f;

            Assert.False(Hold(folder, parameters, true));

            Assert.Equal(3f, parameters.Career.FundsGainMultiplier);
            Assert.Equal(1f, parameters.Career.ScienceGainMultiplier);
            Assert.Empty(messages);
            Assert.Single(logLines, l => l.Contains("[INFO][Race] Difficulty not held at=difficulty-window: race.cfg not used, reason=" + reason));
        }

        // ------------------------------------------------------------------ the controls

        [Theory]
        [InlineData("CAREER", "ScienceGainMultiplier,FundsGainMultiplier,RepGainMultiplier,PartUpgradesInCareer,ImmediateLevelUp")]
        [InlineData("SCIENCE_SANDBOX", "ScienceGainMultiplier,PartUpgradesInCareer,ImmediateLevelUp")]
        [InlineData("SANDBOX", "PartUpgradesInSandbox,ImmediateLevelUp")]
        public void ControlsPerMode(string mode, string keys)
        {
            Assert.Equal(keys, string.Join(",", RaceDifficultyHold.ControlsIn(mode).Select(c => c.Key)));
            Assert.All(RaceDifficultyHold.ControlsIn(mode), c => Assert.Equal(RaceDifficultyHold.CareerKeys.Contains(c.Key), c.IsSlider));
        }

        /// <summary>
        /// Stock builds the switches of its Advanced section from the attributes of its settings: the
        /// table's label keys and modes are those, and a setting offered in the new game window only has no row.
        /// </summary>
        [Fact]
        public void TheSwitches_AreTheOnesStockBuilds()
        {
            var modes = new Dictionary<string, GameParameters.GameMode>
            {
                { "SANDBOX", GameParameters.GameMode.SANDBOX },
                { "SCIENCE_SANDBOX", GameParameters.GameMode.SCIENCE },
                { "CAREER", GameParameters.GameMode.CAREER },
            };
            foreach (string key in RaceDifficultyHold.AdvancedKeys)
            {
                // The data, not the attribute: its constructor needs the game's texts.
                CustomAttributeData stock = typeof(GameParameters.AdvancedParams).GetMember(key).Single().GetCustomAttributesData()
                    .Single(a => a.AttributeType == typeof(GameParameters.CustomParameterUI));
                Dictionary<string, object> named = stock.NamedArguments.ToDictionary(a => a.MemberName, a => a.TypedValue.Value);
                object value;
                bool newGameOnly = named.TryGetValue("newGameOnly", out value) && (bool)value;
                var shownIn = named.TryGetValue("gameMode", out value)
                    ? (GameParameters.GameMode)Convert.ToInt32(value) : GameParameters.GameMode.ANY;
                foreach (string mode in modes.Keys)
                {
                    RaceHeldControl[] rows = RaceDifficultyHold.ControlsIn(mode).Where(c => c.Key == key).ToArray();
                    Assert.Equal(!newGameOnly && (shownIn & modes[mode]) != 0 ? 1 : 0, rows.Length);
                    Assert.All(rows, row => Assert.Equal(stock.ConstructorArguments[0].Value, row.LabelKey));
                }
            }
        }

        [Fact]
        public void TheTooltip_FollowsStocksOwnText()
        {
            Assert.Equal(RaceDifficultyHold.ControlTooltip, RaceDifficultyHold.TooltipFor(null));
            Assert.Equal(RaceDifficultyHold.ControlTooltip, RaceDifficultyHold.TooltipFor(""));
            Assert.Equal("Stock says. " + RaceDifficultyHold.ControlTooltip, RaceDifficultyHold.TooltipFor("Stock says."));
        }
    }
}
