using System;
using System.Collections.Generic;
using System.Linq;
using CommNet;
using Xunit;
using static Parsek.Tests.Race.BoardFixture;

namespace Parsek.Tests.Race
{
    /// <summary>
    /// What the Space Race window says of a player's mods and difficulty settings (multiplayer R3E-15,
    /// R6-05; design 7.12).
    /// </summary>
    public class RaceDisclosureTests
    {
        private static readonly DateTime Now = new DateTime(2026, 12, 23, 10, 0, 0, DateTimeKind.Utc);

        internal static ConfigNode Mods(params string[] idAndVersion)
        {
            var list = new ConfigNode("MOD_LIST");
            foreach (string mod in idAndVersion)
            {
                ConfigNode row = list.AddNode("MOD");
                row.AddValue("id", mod.Split(' ')[0]);
                row.AddValue("version", mod.Split(' ')[1]);
            }
            return list;
        }

        private static ConfigNode Difficulty(Action<GameParameters.FlightParams, GameParameters.AdvancedParams, CommNetParams> change = null)
        {
            var flight = new GameParameters.FlightParams();
            var advanced = new GameParameters.AdvancedParams();
            var commNet = new CommNetParams();
            change?.Invoke(flight, advanced, commNet);
            return RaceInstallFacts.ReadDifficulty(flight, new GameParameters.DifficultyParams(),
                new GameParameters.CareerParams(), advanced, commNet);
        }

        private static RaceManifest Race()
        {
            return new RaceManifest { ModList = Mods("Parsek 1.1.0", "FAR 0.16"), Difficulty = Difficulty() };
        }

        private static RaceDisclosure Of(ConfigNode mods, ConfigNode difficulty)
        {
            return RaceDisclosure.Of(new Standing { Game = new StandingGame { Mods = mods, Difficulty = difficulty } }, Race());
        }

        private const string NoDifference = "You. Put in your folder just now.";

        private static string Hover(RaceDisclosure differs, bool local = true, string name = "<Ana>")
        {
            var player = new RacePlayerBlock { DisplayName = name, IsLocal = local, SharedAt = Now, Disclosure = differs };
            Assert.Equal(differs.Settings.Count > 0 ? "other settings" : "", SpaceRaceText.PlayerWord(player));
            string hover = SpaceRaceText.NameHover(player, Now);
            Assert.InRange(hover.Length, 1, SpaceRaceText.HoverMost);
            return hover;
        }

        [Fact]
        public void TheSameGame_AndOneThatSaysNothing_AreNoDifference()
        {
            Assert.Equal(NoDifference, Hover(Of(Mods("FAR 0.16", "Parsek 1.1.0"), Difficulty())));
            Assert.Equal(NoDifference, Hover(Of(null, null)));
            Assert.Equal(NoDifference, Hover(RaceDisclosure.Of(null, Race())));
            Assert.Equal(NoDifference, Hover(RaceDisclosure.Of(new Standing { Game = new StandingGame { Mods = Mods("X 1"), Difficulty = Difficulty() } },
                new RaceManifest())));
        }

        [Fact]
        public void TestToolsAreSaid_BeforeTheDifferences()
        {
            RaceDisclosure tools = RaceDisclosure.Of(
                new Standing { Game = new StandingGame { TestTooling = true, Mods = Mods("Parsek 1.1.0") } }, Race());
            Assert.Equal("You. Put in your folder just now. Parsek's test tools ran in this game. Other mods: FAR missing.", Hover(tools));
        }

        [Fact]
        public void OtherModsAreNamed()
        {
            Assert.Equal("You. Put in your folder just now. Other mods: MechJeb2 added, FAR missing, Parsek other version.",
                Hover(Of(Mods("Parsek 1.1.1", "MechJeb2 2.14"), Difficulty())));
        }

        [Fact]
        public void ChangedSettingsAreNamed_ThoseThePanelChangesTogetherOnce()
        {
            Assert.Equal("You. Put in your folder just now. Other difficulty settings: reverting flights, kerbal G limits, plasma blackout.",
                Hover(Of(null, Difficulty((flight, advanced, commNet) =>
                {
                    flight.CanRestart = flight.CanLeaveToEditor = !flight.CanRestart;
                    advanced.GKerbalLimits = !advanced.GKerbalLimits;
                    commNet.plasmaBlackout = !commNet.plasmaBlackout;
                }))));
        }

        [Fact]
        public void AKeyThatIsNoStockSetting_IsNotLookedAt()
        {
            ConfigNode own = Difficulty();
            own.AddValue("someModsSetting", "5");
            own.RemoveValue("plasmaBlackout");
            Assert.Equal(NoDifference, Hover(Of(null, own)));
        }

        [Fact]
        public void EverySettingHasAName()
        {
            Assert.Equal(43, RaceDifficulty.Keys.Count());
            foreach (string key in RaceDifficulty.Keys)
                Assert.NotEqual(key, RaceSettingNames.Of(key));
        }

        [Fact]
        public void ManyDifferences_AreCounted()
        {
            RaceDisclosure many = Of(Mods(Enumerable.Range(1000, 9000).Select(i => new string('m', 50) + i + " 1").ToArray()), null);
            string start = "Synced just now. Tick to see WWWWWWWW's flights after the next loading screen.";
            Assert.Equal(start + " Other mods: " + new string('m', 50) + "1000 added, " + new string('m', 50) + "1001 added, " + new string('m', 50) + "1002 added and 8999 more.",
                Hover(many, false, new string('W', 8)));
            // The mods are always said, by their number when the settings leave no room for a name.
            many.Settings.AddRange(RaceDifficulty.Keys);
            Assert.Equal(start + " Other difficulty settings: quickloading, reverting flights, auto-hire, crew respawn, respawn time, part entry purchase, stock vessels, indestructible facilities, resource abundance, reentry heat and 31 more. Other mods: 9002.", Hover(many, false, new string('W', 8)));
        }

        [Fact]
        public void TheWindowGetsItPerPlayer()
        {
            var players = new BoardFixture().Reached(Ana, "Mun/Orbit", Day(20)).Reached(Bogdan, "Mun/Orbit", Day(21));
            players.Of(Ana).Game.Mods = Mods("Parsek 1.1.0");
            RaceManifest race = Race();
            race.LadderId = RaceFormat.LadderStandard1;
            race.Calendar = RaceCalendar.Write(GameCalendar.StockKerbin);
            var rivals = new List<RivalStandingVerdict> { new RivalStandingVerdict { PlayerId = Ana, Shared = players.Of(Ana) } };
            Standing own = players.Of(Bogdan);
            SpaceRaceView view = RaceBoardPresentation.Build(
                RaceBoard.Compute(race, RacePlayerRecords.Build(rivals, Bogdan, own.Look, own), null), race, Bogdan, _ => true);
            Assert.Equal(new[] { "Ana: FAR", "Bogdan: " },
                view.Players.Select(p => p.DisplayName + ": " + string.Join(",", p.Disclosure.Mods.Missing)).OrderBy(t => t));
        }
    }
}
