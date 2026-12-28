using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;
using static Parsek.Tests.Race.BoardFixture;

namespace Parsek.Tests.Race
{
    /// <summary>The Ranking tab of the Space Race window (multiplayer R7-06, R7-08; design 7.13).</summary>
    public class RaceRankingTests
    {
        private static readonly string[] AllOpen = new string[0];

        internal static SpaceRaceView View(BoardFixture players, DateTime? end = null)
        {
            var race = new RaceManifest
            {
                Calendar = RaceCalendar.Write(GameCalendar.StockKerbin), SiteTableId = RaceFormat.SiteTableKerbinEquator1,
                NoRetakes = players.NoRetakes, EndRealTime = end,
            };
            return RaceBoardPresentation.Build(players.Board(), race, Ana, _ => true);
        }

        private static string Names(SpaceRaceView view)
        {
            return string.Join("; ", RaceColumn.Of(view).Select(c => SpaceRaceText.ColumnName(view.Players[c.Player], c.Rank)));
        }

        private static string Lines(SpaceRaceView view, RaceRanking ranking, string player)
        {
            int column = ranking.Columns.FindIndex(c => view.Players[c.Player].PlayerId == player);
            return string.Join("; ", ranking.Lines[column].Select(l => l.Date == null ? l.World + (l.IsOpen ? "" : " shut") + " " + l.Points.ToShort()
                : MilestoneWords.Step(l.Date.Row.LadderRow.Id) + " " + l.Date.PlaceTaken + (l.IsAhead ? " ahead" : "")));
        }

        private static string Gains(IEnumerable<RaceGain> gains)
        {
            return string.Join("; ", gains.Select(g => MilestoneWords.WithWorld(g.Row.LadderRow.Id) + " " + SpaceRaceText.GainPoints(g) + " as " + g.PlaceTaken));
        }

        private static RaceGain Gain(IEnumerable<RaceGain> gains, string milestone)
        {
            return gains.Single(g => g.Row.LadderRow.Id == milestone);
        }

        [Fact]
        public void ThePlayersStandByPoints_AndThoseLevelShareARank()
        {
            // Points in order of the names: 25, 31, 25, 0.
            var race = new BoardFixture().Reached(Ana, "Mun/Orbit", Day(5)).Reached(Bogdan, "Mun/Landing", Day(9)).Reached(Carol, "Mun/ReturnFromOrbit", Day(9));
            race.Of(Dan);
            SpaceRaceView view = View(race);
            Assert.Equal("1. Bogdan; 2. Ana; 2. Carol; Dan", Names(view));
            Assert.Equal(new[] { 1f, 25f / 31, 25f / 31, 0f }, RaceColumn.Of(view).Select(c => c.Share));
        }

        /// <summary>The board goes by the ids, which are chance.</summary>
        [Fact]
        public void PlayersLevelOnPoints_StandByName()
        {
            SpaceRaceView view = View(new BoardFixture().Reached(Ana, "Mun/Orbit", Day(5)).Reached(Bogdan, "Mun/ReturnFromOrbit", Day(9)));
            view.Players.Reverse();
            Assert.Equal("1. Ana; 1. Bogdan", Names(view));
        }

        [Fact]
        public void WithNoPoints_NobodyHasARank_AndNoBarIsDrawn()
        {
            var race = new BoardFixture();
            race.Of(Ana);
            race.Of(Bogdan);
            SpaceRaceView view = View(race);
            Assert.Equal("Ana; Bogdan", Names(view));
            Assert.All(RaceColumn.Of(view), c => Assert.Equal(0f, c.Share));
        }

        [Fact]
        public void AColumnListsWhatWasReached_UnderItsWorldsPoints()
        {
            SpaceRaceView view = View(new BoardFixture().Reached(Ana, "Mun/Orbit", Day(5)).Reached(Ana, "Mun/Flyby", Day(4)).Reached(Bogdan, "Mun/Orbit", Day(8))
                .Reached(Bogdan, "Minmus/Orbit", Day(12)));
            RaceRanking ranking = RaceRanking.Build(view, Day(10), AllOpen);
            Assert.Equal("Mun 51; Fly-by 1; Orbit 1", Lines(view, ranking, Ana));
            // 75 percent of 25, a half up; the one after the own day is said to be ahead.
            Assert.Equal("Mun 19; Orbit 2; Minmus 28; Orbit 1 ahead", Lines(view, ranking, Bogdan));
            Assert.Equal("Mun shut 19; Minmus 28; Orbit 1 ahead", Lines(view, RaceRanking.Build(view, Day(10), new[] { "Mun" }), Bogdan));
        }

        [Fact]
        public void TheWorldsAddUpToThePlayersPoints()
        {
            SpaceRaceView view = View(new BoardFixture().Reached(Ana, "ReachedSpace", Day(1)).Reached(Bogdan, "ReachedSpace", Day(1)).Reached(Carol, "ReachedSpace", Day(1))
                .Reached(Bogdan, "Mun/Orbit", Day(5)).Reached(Ana, "Mun/Orbit", Day(6)).Reached(Ana, "Minmus/SurfaceEVA", Day(6)));
            RaceRanking ranking = RaceRanking.Build(view, Day(10), AllOpen);
            for (int column = 0; column < ranking.Columns.Count; column++)
            {
                RacePoints sum = ranking.Lines[column].Where(l => l.Date == null).Aggregate(default(RacePoints), (a, l) => a + l.Points);
                Assert.Equal(view.Players[ranking.Columns[column].Player].Points.ToDisplay(), sum.ToDisplay());
            }
        }

        // --- what to do next ---

        [Fact]
        public void FlyingOn_GivesThePlaceBehindTheDatesThatAreOver()
        {
            SpaceRaceView view = View(new BoardFixture().Reached(Ana, "Mun/Flyby", Day(3)).Reached(Bogdan, "Mun/Orbit", Day(5)).Reached(Carol, "Mun/Orbit", Day(6))
                .Reached(Bogdan, "Mun/Landing", Day(20)));
            RaceRanking ranking = RaceRanking.Build(view, Day(10), AllOpen);
            RaceGain third = Gain(ranking.FlyOn, "Mun/Orbit"), before = Gain(ranking.FlyOn, "Mun/Landing"), free = Gain(ranking.FlyOn, "Mun/SurfaceEVA");
            Assert.Equal("3 +13", third.PlaceTaken + " " + SpaceRaceText.GainPoints(third));
            Assert.Equal("Mun orbit. As 3rd you get 13 of 25 points.", SpaceRaceText.GainHover(view, third, false));
            Assert.Equal("1 +31", before.PlaceTaken + " " + SpaceRaceText.GainPoints(before));
            Assert.Equal("Mun landing. Be there before Bogdan's day 20, 1:00:00 and you are 1st: 31 points.", SpaceRaceText.GainHover(view, before, false));
            Assert.Equal("1 +12", free.PlaceTaken + " " + SpaceRaceText.GainPoints(free));
            Assert.Equal("Mun surface walk. The first to score it gets 12 points.", SpaceRaceText.GainHover(view, free, false));
            Assert.Equal(ranking.FlyOn.OrderByDescending(g => g.Points).ToList(), ranking.FlyOn);
        }

        /// <summary>A rival's date that brings nothing stands in their column, so nobody is said to have reached it.</summary>
        [Fact]
        public void AMilestoneReachedWithoutPoints_IsSaidToBeUnscored()
        {
            SpaceRaceView view = View(new BoardFixture().Reached(Ana, "ReachedSpace", Day(1)).Reached(Bogdan, "Kerbin/Orbit", Day(1)).With(Bogdan, ToolKind.CheatTeleport, Day(1) - 60));
            RaceGain orbit = Gain(RaceRanking.Build(view, Day(3), AllOpen).FlyOn, "Kerbin/Orbit");
            string before, after;
            SpaceRaceText.GainPlace(orbit, out before, out after);
            Assert.Equal("nobody scored it yet", before + after);
            Assert.Equal("Kerbin orbit. The first to score it gets 24 points.", SpaceRaceText.GainHover(view, orbit, false));
        }

        /// <summary>The window makes the list anew when a rival's date passes, not only with the next day.</summary>
        [Fact]
        public void WhatCanBeGained_IsOver_WhenTheOwnClockPassesARivalsDate()
        {
            SpaceRaceView view = View(new BoardFixture().Reached(Ana, "Mun/Flyby", Day(3)).Reached(Bogdan, "Mun/Orbit", Day(8)));
            RaceRanking ranking = RaceRanking.Build(view, Day(8) - 60, AllOpen);
            Assert.Equal(1, Gain(ranking.FlyOn, "Mun/Orbit").PlaceTaken);
            Assert.False(ranking.IsOver(Day(8) - 60, Day(8) - 1));
            Assert.True(ranking.IsOver(Day(8) - 60, Day(8)));
            Assert.Equal(2, Gain(RaceRanking.Build(view, Day(8), AllOpen).FlyOn, "Mun/Orbit").PlaceTaken);
            Assert.False(ranking.IsOver(Day(8), Day(9)));
            // Back again.
            Assert.True(ranking.IsOver(Day(8), Day(7)));
        }

        [Theory]
        [InlineData(24, 1, "24")]
        [InlineData(31, 3, "10.3")]
        [InlineData(21, 2, "10.5")]
        [InlineData(325, 3, "108")]
        public void ANarrowBox_HasOneDecimalAtMost(int points, int holders, string says)
        {
            Assert.Equal(says, RacePoints.FromWhole(points).Share(holders).ToBox());
        }

        /// <summary>On a screen 1280 wide the four columns do not fit beside the main window.</summary>
        [Theory]
        [InlineData(1920f, 320f, 1100f)]
        [InlineData(1280f, 180f, 1100f)]
        [InlineData(853f, 0f, 853f)]
        public void TheWindowOpensWholeOnTheScreen(float screen, float x, float width)
        {
            UnityEngine.Rect rect = SpaceRaceWindowUI.FirstOpenRect(new UnityEngine.Rect(20f, 100f, 250f, 316f), screen);
            Assert.Equal(new[] { x, width }, new[] { rect.x, rect.width });
        }

        [Fact]
        public void GoingBack_GivesThe1stPlaceOfADateThatIsOver_LessWhatThePlayerHas()
        {
            SpaceRaceView view = View(new BoardFixture().Reached(Bogdan, "Mun/Orbit", Day(5)).Reached(Ana, "Mun/Orbit", Day(8)).Reached(Bogdan, "Mun/Flyby", Day(4))
                .Reached(Ana, "Mun/Landing", Day(9)).Reached(Bogdan, "Minmus/Orbit", Day(12)));
            RaceRanking ranking = RaceRanking.Build(view, Day(10), AllOpen);
            Assert.Equal("Mun fly-by +26 as 1; Mun orbit +6 as 1", Gains(ranking.GoBack));
            Assert.Equal("Mun orbit. Be there before Bogdan's day 5, 1:00:00 and you are 1st: 25 points in place of the 19 you have. That day is behind you, so go back first.",
                SpaceRaceText.GainHover(view, ranking.GoBack[1], true));
            Assert.DoesNotContain(ranking.FlyOn, g => g.Row.LadderRow.Id == "Mun/Orbit");
        }

        [Fact]
        public void InAGameWithoutRetakes_NothingIsWonBack_AndAKnownDateIsNotBeaten()
        {
            BoardFixture race = new BoardFixture { NoRetakes = true }.Reached(Bogdan, "Mun/Orbit", Day(5)).Reached(Bogdan, "Mun/Landing", Day(20));
            race.Of(Ana);
            SpaceRaceView view = View(race);
            RaceRanking ranking = RaceRanking.Build(view, Day(10), AllOpen);
            Assert.Empty(ranking.GoBack);
            Assert.Equal(2, Gain(ranking.FlyOn, "Mun/Landing").PlaceTaken);
        }

        [Fact]
        public void OnlyReachedWorldsAreOffered_AndTheNextOneWhenTheyAreDone()
        {
            var race = new BoardFixture();
            race.Of(Ana);
            SpaceRaceView view = View(race);
            Assert.All(RaceRanking.Build(view, Day(1), AllOpen).FlyOn, g => Assert.True((RaceLadder.BodyOf(g.Row.LadderRow.Id) ?? "Kerbin") == "Kerbin"));

            RaceLadder ladder;
            Assert.True(RaceLadder.TryGet(RaceFormat.LadderStandard1, out ladder));
            foreach (LadderMilestone row in ladder.Rows.Where(r => (RaceLadder.BodyOf(r.Id) ?? "Kerbin") == "Kerbin"))
                race.Reached(Ana, row.Id, Day(2));
            List<RaceGain> next = RaceRanking.Build(View(race), Day(3), AllOpen).FlyOn;
            Assert.NotEmpty(next);
            Assert.Single(next.Select(g => RaceLadder.BodyOf(g.Row.LadderRow.Id)).Distinct());
        }

        [Fact]
        public void AMilestoneFlownWithoutPoints_IsNotOfferedAgain()
        {
            SpaceRaceView view = View(new BoardFixture().Reached(Ana, "Mun/Orbit", Day(5)).With(Ana, ToolKind.CheatOption, Day(5)));
            Assert.DoesNotContain(RaceRanking.Build(view, Day(10), AllOpen).FlyOn, g => g.Row.LadderRow.Id == "Mun/Orbit");
        }

        // --- the words under a name ---

        [Theory]
        [InlineData("2026-12-26 00:01", "today")]
        [InlineData("2026-12-27 09:00", "today")] // the other PC's clock is ahead
        [InlineData("2026-12-25 23:59", "yesterday")]
        [InlineData("2026-12-17 12:00", "9 days ago")]
        public void DaysAreCountedAsOnTheWall(string then, string says)
        {
            DateTime at = DateTime.Parse(then, System.Globalization.CultureInfo.InvariantCulture);
            Assert.Equal(says, SpaceRaceText.DaysAgo(at, new DateTime(2026, 12, 26, 0, 30, 0)));
        }

        [Fact]
        public void WhatWasSyncedIsSaid_AndOfTheOwnColumnOnlyThatItIsInTheFolder()
        {
            var now = new DateTime(2026, 12, 26, 12, 0, 0);
            Assert.Equal("in your folder", SpaceRaceText.Synced(new RacePlayerBlock { IsLocal = true, SharedAt = now.AddDays(-3) }, now));
            Assert.Equal("not in your folder yet", SpaceRaceText.Synced(new RacePlayerBlock { IsLocal = true }, now));
            Assert.Equal("nothing synced yet", SpaceRaceText.Synced(new RacePlayerBlock(), now));
            Assert.Equal("synced 3 days ago", SpaceRaceText.Synced(new RacePlayerBlock { SharedAt = now.AddDays(-3).ToUniversalTime() }, now));
        }

        [Fact]
        public void HowFarAPlayerHasFlown_IsTheDayTheLastSharedFlightEnds()
        {
            var race = new BoardFixture().Reached(Bogdan, "Mun/Orbit", Day(5));
            race.Of(Ana);
            race.Of(Bogdan).FrontierUT = Day(64);
            SpaceRaceView view = View(race);
            Assert.Equal("flown to day 64", SpaceRaceText.FlownTo(view.Players.Single(p => p.PlayerId == Bogdan), 61));
            Assert.Equal("you are on day 61", SpaceRaceText.FlownTo(view.Players.Single(p => p.IsLocal), 61));
        }

        [Theory]
        [InlineData("ReachedSpace", "Reach space")]
        [InlineData("Kerbin/Orbit", "Kerbin orbit")]
        [InlineData("Kerbin/Docking", "Docking")]
        [InlineData("Kerbin/ReturnFromOrbit", "Home from orbit")]
        [InlineData("Mun/Landing", "Mun landing")]
        [InlineData("Mun/SurfaceEVA", "Mun surface walk")]
        [InlineData("Mun/ReturnFromSurface", "Home from Mun surface")]
        [InlineData("Mun/Anomaly", "Mun anomaly")]
        [InlineData("Kerbin/Anomaly", "Kerbin anomaly")]
        [InlineData("Kerbin/KSCLanding", "Space center landing")]
        [InlineData("Kerbin/RunwayLanding", "Runway landing")]
        [InlineData("Kerbin/LaunchPadLanding", "Launch pad landing")]
        [InlineData("Kerbin/AllMoons", "All moons of Kerbin")]
        [InlineData("Jool/AllMoons", "All moons of Jool")]
        [InlineData("Kerbin/Flags5", "Flags on 5 worlds")]
        [InlineData("Kerbin/Flags14", "Flags on 14 worlds")]
        public void AwayFromItsHeading_AMilestoneNamesItsWorld(string id, string says)
        {
            Assert.Equal(says, MilestoneWords.WithWorld(id));
        }

        [Fact]
        public void EveryMilestoneHasShortWordsOfItsOwn()
        {
            RaceLadder ladder;
            Assert.True(RaceLadder.TryGet(RaceFormat.LadderStandard1, out ladder));
            List<string> words = ladder.Rows.Select(r => MilestoneWords.WithWorld(r.Id)).ToList();
            Assert.Equal(words.Count, words.Distinct().Count());
            Assert.All(words, w => Assert.InRange(w.Length, 4, 26));
        }

        // --- the columns' places ---

        [Theory]
        [InlineData(624f, false, false)] // the narrowest window
        [InlineData(980f, true, true)]
        public void FourColumnsFillTheWidth_AndANarrowOneDropsTheDay(float right, bool hasDay, bool hasWord)
        {
            SpaceRaceSeats seats = SpaceRaceSeats.For(4f, right);
            Assert.InRange(seats.X(3) + seats.Width, right - 0.01f, right + 0.01f);
            Assert.Equal(hasDay, seats.HasDay);
            Assert.Equal(hasWord, seats.HasWord);
            Assert.True(seats.Width > 0);
        }
    }
}
