using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using Xunit;
using static Parsek.Tests.Race.BoardFixture;

namespace Parsek.Tests.Race
{
    /// <summary>
    /// The extra entries on a board (multiplayer R7-15, design 7.9). The rows and their points as data are in
    /// <see cref="LadderStandard1Tests"/>.
    /// </summary>
    public class LadderAchievementsTests
    {
        private const string MunPicture = "POIMunUFO", MunArch = "POIMunRockArch00", Moons = "Kerbin/AllMoons";
        private static readonly string[] JoolMoons = { "Laythe", "Vall", "Tylo", "Bop", "Pol" };
        private static readonly string[] Worlds = { "Mun", "Minmus", "Duna", "Ike", "Eve" };

        private readonly BoardFixture race = new BoardFixture();

        private static double[] Dates(RaceBoard board, string row, string player)
        {
            return Cell(board, row, player).Entries.Select(e => e.Reached.UT).ToArray();
        }

        // --- anomalies ---

        /// <summary>Owner, 2026-12-28: "just mention that a player found an anomaly on a planet".</summary>
        [Fact]
        public void EachAnomalyOfAWorld_IsTheSameEntry_AndTheFirstOneFoundCounts()
        {
            RaceBoard board = race.Reached(Ana, MunPicture, Day(20)).Reached(Ana, MunArch, Day(12)).Reached(Bogdan, MunPicture, Day(15)).Board();
            Assert.Equal("Mun/Anomaly: Ana @" + Day(12).ToString("R", CultureInfo.InvariantCulture) + " 17.00", Held(board));
            Assert.Equal(new[] { Day(12), Day(20) }, Dates(board, "Mun/Anomaly", Ana));
            Assert.Equal(2, Cell(board, "Mun/Anomaly", Bogdan).PlaceTaken);
        }

        /// <summary>catches: an anomaly of a world that is not in this game shown as one that can be watched (its id names no world by itself).</summary>
        [Fact]
        public void AnAnomalyOfAWorldThisGameDoesNotHave_CannotBeWatched()
        {
            race.Bodies = new[] { "Kerbin", "Minmus" };
            RaceBoard board = race.Reached(Bogdan, MunPicture, Day(9)).Reached(Bogdan, "POIMinmusMonolith00", Day(9)).Reached(Ana, "ReachedSpace", Day(1)).Board();
            Assert.Equal(ClaimStatus.CannotWatchHere, Cell(board, "Mun/Anomaly", Bogdan).Entries.Single().Marks);
            Assert.Equal(ClaimStatus.None, Cell(board, "Minmus/Anomaly", Bogdan).Entries.Single().Marks);
            Assert.Equal(ClaimStatus.None, Cell(board, "ReachedSpace", Ana).Entries.Single().Marks);
        }

        /// <summary>No word that a player reads says what was found.</summary>
        [Fact]
        public void NoWordNamesTheAnomaly()
        {
            string[] names = LadderStandard1.Rows.Where(r => r.Id.EndsWith("/Anomaly", StringComparison.Ordinal))
                .SelectMany(r => r.StockIds.Select(id => id.Substring(3 + RaceLadder.BodyOf(r.Id).Length))).ToArray();
            RaceBoard before = race.Reached(Ana, MunArch, Day(20)).Board();
            RaceTold told = RaceMessages.Since(null, before, Ana, GameCalendar.StockKerbin, false).Told;
            RaceNews news = RaceMessages.Since(told, race.Reached(Bogdan, MunPicture, Day(9)).Reached(Bogdan, "POIDunaFace", Day(30)).Board(), Ana,
                GameCalendar.StockKerbin, false);
            Assert.Equal(2, news.Messages.Count);
            var words = new List<string>(news.Messages.Select(m => m.Text));
            Assert.Contains(words, w => w.Contains("Mun anomaly"));
            Assert.Contains("Bogdan: Duna anomaly, day 30 (1st)", words);
            foreach (LadderMilestone row in LadderStandard1.Rows)
                words.AddRange(new[] { MilestoneWords.Step(row.Id), MilestoneWords.WithWorld(row.Id), SpaceRaceText.StepHover(row.Id) ?? "" });
            Assert.All(words, w => Assert.DoesNotContain(names, name => Regex.IsMatch(w, "\\b" + name + "\\b", RegexOptions.IgnoreCase)));
            Assert.All(words, w => Assert.DoesNotContain("POI", w));
        }

        // --- landings at home ---

        [Fact]
        public void EachLandingAtHome_IsAnEntryOfItsOwn()
        {
            RaceBoard board = race.Reached(Ana, "KSCLanding", Day(3)).Reached(Ana, "RunwayLanding", Day(4)).Reached(Ana, "LaunchPadLanding", Day(5)).Board();
            Assert.Equal(new[] { "KSCLanding", "RunwayLanding", "LaunchPadLanding" }.Select(l => "Kerbin/" + l),
                board.Rows.Where(r => r.Holders.Count > 0).Select(r => r.LadderRow.Id));
            Assert.Equal(15, LadderStandard1.Rows.Where(r => Cell(board, r.Id, Ana).PlaceTaken == 1).Sum(r => r.Points));
        }

        // --- sets ---

        [Fact]
        public void AllMoons_HasTheDateAndTheFlightOfTheLastOne_AndASplashdownIsALanding()
        {
            for (int i = 0; i < JoolMoons.Length; i++)
            {
                Assert.Empty(Dates(race.Reached(Ana, "Mun/Flyby", Day(1)).Board(), "Jool/AllMoons", Ana));
                race.Reached(Ana, JoolMoons[i] + (i == 0 ? "/Splashdown" : "/Landing"), Day(50 - i));
            }
            BoardEntry set = Cell(race.Board(), "Jool/AllMoons", Ana).Entries.Single();
            Assert.Equal(Day(50), set.Reached.UT);
            Assert.Equal("Jool/AllMoons", set.Reached.MilestoneId);
            Assert.Equal(Cell(race.Board(), "Laythe/Landing", Ana).Entries.Single().Reached.RecordingId, set.Reached.RecordingId);
        }

        /// <summary>The same world twice is one world, and Kerbin is none.</summary>
        [Fact]
        public void Flags_CountWorlds_NotFlags_AndAWalkIsNoFlag()
        {
            foreach (string world in Worlds.Take(4))
                race.Reached(Ana, world + "/FlagPlant", Day(10));
            race.Reached(Ana, "Mun/FlagPlant", Day(11)).Reached(Ana, "Eve/SurfaceEVA", Day(12)).Reached(Ana, "Kerbin/FlagPlant", Day(12));
            Assert.Empty(Dates(race.Board(), "Kerbin/Flags5", Ana));
            race.Reached(Ana, "Eve/FlagPlant", Day(30));
            Assert.Equal(new[] { Day(30) }, Dates(race.Board(), "Kerbin/Flags5", Ana));
            Assert.Empty(Dates(race.Board(), "Kerbin/Flags10", Ana));
        }

        [Fact]
        public void APartThatDoesNotScore_CompletesNoSet()
        {
            race.Reached(Ana, "Mun/Landing", Day(10)).Reached(Ana, "Minmus/Landing", Day(20)).With(Ana, ToolKind.CheatTeleport, Day(20));
            Assert.False(Cell(race.Board(), "Minmus/Landing", Ana).Entries.Single().Scores);
            Assert.Empty(Dates(race.Board(), Moons, Ana));
        }

        /// <summary>catches: a name of our own in somebody's file taken for a date.</summary>
        [Theory]
        [InlineData("Kerbin/AllMoons")]
        [InlineData("Kerbin/Flags5")]
        [InlineData("Mun/Anomaly")]
        [InlineData("Kerbin/RunwayLanding")]
        public void AFileThatNamesAnExtraEntry_ClaimsNothing(string name)
        {
            RaceBoard board = race.Reached(Bogdan, name, Day(2)).Board();
            Assert.Equal("", Held(board));
            Assert.Empty(Dates(board, name, Bogdan));
        }

        /// <summary>After a rewind a set moves to its earlier date, and the date it had stays behind it.</summary>
        [Fact]
        public void AnEarlierPart_MovesTheSet_AndTheFormerDateStays()
        {
            race.ReachedSince(Ana, "Mun/Landing", Day(10), 1).ReachedSince(Ana, "Minmus/Landing", Day(40), 2).ReachedSince(Ana, "Minmus/Landing", Day(20), 4);
            BoardCell cell = Cell(race.Board(), Moons, Ana);
            Assert.Equal(new[] { Day(20), Day(40) }, cell.Entries.Select(e => e.Reached.UT));
            Assert.Equal(new[] { 4, 2 }, cell.Entries.Select(e => e.Reached.Since));
            // An earlier Mun landing moves nothing: Minmus was the last.
            race.ReachedSince(Ana, "Mun/Landing", Day(5), 5);
            Assert.Equal(new[] { Day(20), Day(40) }, Dates(race.Board(), Moons, Ana));
        }

        /// <summary>Parts that were shared together complete the set at once, in whatever order the file lists them.</summary>
        [Fact]
        public void PartsSharedTogether_GiveOneDate()
        {
            race.ReachedSince(Ana, "Minmus/Landing", Day(40), 3).ReachedSince(Ana, "Mun/Landing", Day(30), 3).ReachedSince(Ana, "Minmus/Landing", Day(20), 3);
            BoardEntry set = Cell(race.Board(), Moons, Ana).Entries.Single();
            Assert.Equal(Day(30), set.Reached.UT);
            Assert.Equal(3, set.Reached.Since);
        }

        /// <summary>Ana goes back for an earlier Minmus landing after she saw that Bogdan has both moons.</summary>
        [Theory]
        [InlineData(false, "Ana", 20)]
        [InlineData(true, "Bogdan", 30)]
        public void NoRetakes_HoldsForASetToo(bool noRetakes, string holder, int day)
        {
            race.ReachedSince(Bogdan, "Mun/Landing", Day(30), 2).ReachedSince(Bogdan, "Minmus/Landing", Day(30), 2)
                .ReachedSince(Ana, "Mun/Landing", Day(10), 1).ReachedSince(Ana, "Minmus/Landing", Day(40), 1)
                .ReachedSince(Ana, "Minmus/Landing", Day(20), 5).Saw(Ana, 5, Bogdan, 2);
            race.NoRetakes = noRetakes;
            BoardRow row = Row(race.Board(), Moons);
            Assert.Equal(holder, race.Board().Players[row.Holders.Single()].DisplayName);
            Assert.Equal(Day(day), row.HeldUT);
        }

        /// <summary>A set that nobody has is no next step; one that a rival has is.</summary>
        [Fact]
        public void TheRankingTab_SuggestsASetOnlyWhenARivalHasIt()
        {
            race.Reached(Ana, "Kerbin/Orbit", Day(1)).Reached(Bogdan, "Mun/Landing", Day(30));
            Assert.DoesNotContain(Gains(), g => g.Row.LadderRow.IsSet);
            race.Reached(Bogdan, "Minmus/Landing", Day(31));
            Assert.Equal(Moons, Gains().Single(g => g.Row.LadderRow.IsSet).Row.LadderRow.Id);
        }

        private List<RaceGain> Gains()
        {
            return RaceRanking.Build(RaceRankingTests.View(race), Day(2), new string[0]).FlyOn;
        }

        // --- the green monoliths ---

        /// <summary>Stock draws their places from the save's seed, so everybody's must be the same, on every PC and in every build.</summary>
        [Fact]
        public void EveryPlayersSaveOfOneRace_HasTheSameSeed()
        {
            string[] ids = Enumerable.Range(0, 200).Select(_ => RaceIds.NewRaceId()).ToArray();
            Assert.All(ids, id => Assert.InRange(RaceIds.GameSeed(id), 0, int.MaxValue));
            Assert.Equal(ids.Length, ids.Select(RaceIds.GameSeed).Distinct().Count());
            Assert.Equal(562095879, RaceIds.GameSeed("race_0123456789abcdef0123456789abcdef"));
        }
    }
}
