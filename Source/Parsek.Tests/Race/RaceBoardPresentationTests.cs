using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using Parsek.Tests.Generators;
using Xunit;
using static Parsek.Tests.Race.BoardFixture;

namespace Parsek.Tests.Race
{
    /// <summary>What the Space Race window shows and says (multiplayer R4-09, R4-10; design 7.13).</summary>
    public class RaceBoardPresentationTests
    {
        private const double FarAway = 1e16;

        private static SpaceRaceView View(BoardFixture players, string own = Ana, Func<string, bool> isShown = null, string siteTable = null)
        {
            var race = new RaceManifest
            {
                Calendar = RaceCalendar.Write(GameCalendar.StockKerbin),
                SiteTableId = siteTable ?? RaceFormat.SiteTableKerbinEquator1,
            };
            return RaceBoardPresentation.Build(players.Board(own), race, own, isShown ?? (_ => true));
        }

        private static IReadOnlyList<LadderMilestone> Ladder()
        {
            RaceLadder ladder;
            Assert.True(RaceLadder.TryGet(RaceFormat.LadderStandard1, out ladder));
            return ladder.Rows;
        }

        private static RaceCellView CellOf(SpaceRaceView view, string milestone, string player)
        {
            return view.Lines.Single(l => l.Row != null && l.Row.LadderRow.Id == milestone).Cells[Place(view, player)];
        }

        private static int Place(SpaceRaceView view, string player)
        {
            return view.Players.FindIndex(p => p.PlayerId == player);
        }

        private static string Text(SpaceRaceView view, string milestone, string player)
        {
            return SpaceRaceText.Cell(CellOf(view, milestone, player));
        }

        private static string Hover(SpaceRaceView view, string milestone, string player)
        {
            return SpaceRaceText.CellHover(view, CellOf(view, milestone, player));
        }

        // --- dates ---

        [Theory]
        [InlineData(0, "day 1, 0:00:00")]
        [InlineData(21599.9, "day 1, 5:59:59")]
        [InlineData(21600, "day 2, 0:00:00")]
        [InlineData(656045.9, "day 31, 2:14:05")]
        [InlineData(9201600, "day 427, 0:00:00")] // no year
        [InlineData(-1, "day ?")]
        [InlineData(double.NaN, "day ?")]
        [InlineData(double.PositiveInfinity, "day ?")]
        [InlineData(FarAway, "day ?")]
        public void ADateIsADayAndATimeOfTheRacesCalendar(double ut, string text)
        {
            Assert.Equal(text, SpaceRaceText.DayAndTime(RaceDate.Of(ut, GameCalendar.StockKerbin)));
        }

        [Fact]
        public void AnEarthRace_HasEarthDays()
        {
            Assert.Equal("day 2, 0:00:01", SpaceRaceText.DayAndTime(RaceDate.Of(86401, GameCalendar.StockEarth)));
        }

        // --- the table ---

        [Fact]
        public void EveryFirstIsListed_UnderItsBody_AndTheOpenOnesAreCounted()
        {
            SpaceRaceView view = View(new BoardFixture().Reached(Ana, "Kerbin/Orbit", Day(3)).Reached(Bogdan, "Mun/Flyby", Day(9)));
            int firsts = Ladder().Count;
            Assert.Equal(firsts, view.Lines.Count(l => l.Row != null));
            Assert.Equal(firsts - 2, view.OpenFirsts);
            string[] headings = view.Lines.Where(l => l.Row == null).Select(l => l.World).ToArray();
            Assert.Equal(headings.Distinct(), headings);
            Assert.Equal("Kerbin", headings[0]);
            Assert.Null(view.Lines[0].Row);
            Assert.All(view.Lines.Where(l => l.Row != null), l => Assert.Equal(RaceLadder.BodyOf(l.Row.LadderRow.Id) ?? "Kerbin", l.World));
        }

        [Fact]
        public void ACellNamesTheDay_AndTheTimeWhenTheDayDoesNotSayWhoWasFirst()
        {
            SpaceRaceView view = View(new BoardFixture()
                .Reached(Ana, "Mun/Orbit", Day(20)).Reached(Bogdan, "Mun/Orbit", Day(20) + 60).Reached(Carol, "Mun/Orbit", Day(21))
                .Reached(Ana, "Mun/Flyby", Day(19)).Reached(Bogdan, "Mun/Flyby", Day(20)));
            Assert.Equal("day 20, 1:00:00", Text(view, "Mun/Orbit", Ana));
            Assert.Equal("day 20, 1:01:00", Text(view, "Mun/Orbit", Bogdan));
            Assert.Equal("day 21", Text(view, "Mun/Orbit", Carol));
            Assert.Equal("day 19", Text(view, "Mun/Flyby", Ana));
            Assert.Equal("", Text(view, "Mun/Flyby", Carol));
            Assert.Equal("", Hover(view, "Mun/Flyby", Carol));
            Assert.Equal("Ana, day 20, 1:00:00 (a race day is 6 hours). First: 2.00 points.", Hover(view, "Mun/Orbit", Ana));
            Assert.Equal("Bogdan, day 20, 1:01:00 (a race day is 6 hours).", Hover(view, "Mun/Orbit", Bogdan));
        }

        [Fact]
        public void ASharedFirst_NamesTheOthers()
        {
            SpaceRaceView view = View(new BoardFixture().Reached(Ana, "ReachedSpace", 500).Reached(Bogdan, "ReachedSpace", 500.5)
                .Reached(Carol, "ReachedSpace", 500.9));
            Assert.Equal("Bogdan, day 1, 0:08:20 (a race day is 6 hours). First in the same second as Ana and Carol: 0.33 points each.",
                Hover(view, "ReachedSpace", Bogdan));
            Assert.All(new[] { Ana, Bogdan, Carol }, p => Assert.True(CellOf(view, "ReachedSpace", p).Date.Holds));
        }

        [Fact]
        public void TheOtherDatesOfAPlayer_AreCounted_AndThreeAreNamed()
        {
            var players = new BoardFixture();
            foreach (int day in new[] { 60, 31, 55, 40, 70 })
                players.Reached(Ana, "Mun/Landing", Day(day));
            SpaceRaceView view = View(players);
            Assert.Equal("day 31 +4", Text(view, "Mun/Landing", Ana));
            Assert.EndsWith(" Also on day 40, day 55, day 60 and 1 more.", Hover(view, "Mun/Landing", Ana));
        }

        [Fact]
        public void ADateThatDoesNotCount_IsMarked_AndTheHoverSaysWhy()
        {
            var players = new BoardFixture { Bodies = new[] { "Kerbin" } };
            players.Claims(Ana, "Kerbin/Orbit", Day(3), null).Claims(Bogdan, "Kerbin/Orbit", FarAway, null)
                .Reached(Bogdan, "Mun/Orbit", Day(4));
            SpaceRaceView view = View(players);
            Assert.Equal("day 3 ?", Text(view, "Kerbin/Orbit", Ana));
            Assert.Contains("0 points: no flight was recorded then.", Hover(view, "Kerbin/Orbit", Ana));
            Assert.False(CellOf(view, "Kerbin/Orbit", Ana).Date.Holds);
            Assert.StartsWith("day ? ?", Text(view, "Kerbin/Orbit", Bogdan));
            Assert.StartsWith("Bogdan, day ?. ", Hover(view, "Kerbin/Orbit", Bogdan));
            Assert.Equal("day 4 *", Text(view, "Mun/Orbit", Bogdan));
            Assert.Contains("your game does not have this body", Hover(view, "Mun/Orbit", Bogdan));
        }

        [Fact]
        public void ByDate_IsOneOrderOnEveryPC()
        {
            var players = new BoardFixture().Reached(Ana, "Mun/Orbit", Day(20)).Reached(Bogdan, "Mun/Orbit", Day(20))
                .Reached(Ana, "Mun/Flyby", Day(20)).Reached(Ana, "Mun/Orbit", Day(30)).Reached(Bogdan, "Kerbin/Orbit", Day(2));
            string expected = "bogdan Kerbin/Orbit 2 True|ana Mun/Flyby 20 True|ana Mun/Orbit 20 True|bogdan Mun/Orbit 20 True|ana Mun/Orbit 30 False";
            foreach (string own in new[] { Ana, Bogdan })
            {
                SpaceRaceView view = View(players, own);
                Assert.Equal(expected, string.Join("|", view.Dates.Select(d => view.Players[d.Player].PlayerId + " "
                    + d.Row.LadderRow.Id + " " + d.When.Day + " " + d.Holds)));
            }
        }

        // --- the header ---

        [Fact]
        public void AHeaderSaysPointsFrontierAndSite()
        {
            var players = new BoardFixture().Reached(Ana, "Mun/Orbit", Day(20)).Reached(Bogdan, "Mun/Orbit", Day(20) + 0.1);
            players.Of(Ana).FrontierUT = Day(61);
            players.Of(Ana).Look.SiteSlot = 2;
            players.Of(Ana).Look.Look = 3;
            players.Of(Ana).ExportedRealTime = new DateTime(2026, 12, 20, 10, 0, 0, DateTimeKind.Utc);
            players.Of(Bogdan).Look.SiteSlot = 0;
            SpaceRaceView view = View(players, Bogdan, id => id != Ana);
            RacePlayerBlock ana = view.Players[Place(view, Ana)], own = view.Players[Place(view, Bogdan)];
            Assert.Equal("1.00 points, 1 first", SpaceRaceText.Score(ana));
            Assert.Equal("at day 61", SpaceRaceText.Frontier(ana));
            Assert.Equal("site 2, 520 m", SpaceRaceText.Site(ana));
            Assert.Equal(3, ana.Look);
            Assert.False(ana.FlightsShown);
            Assert.StartsWith("KSC, ", SpaceRaceText.Site(own));
            Assert.True(own.IsLocal && own.FlightsShown);
            var now = new DateTime(2026, 12, 22, 11, 0, 0, DateTimeKind.Utc);
            Assert.Equal("Shared 2 days ago. Tick to see Ana's flights, from the next scene on.", SpaceRaceText.NameHover(ana, now));
            Assert.StartsWith("You. ", SpaceRaceText.NameHover(own, now));
        }

        [Theory]
        [InlineData(-1)] // nothing says it
        [InlineData(9)] // a table with more sites than this build knows
        public void AnUnknownSite_IsLeftOut(int slot)
        {
            var players = new BoardFixture();
            players.Of(Ana).Look.SiteSlot = slot;
            Assert.Equal("", SpaceRaceText.Site(View(players).Players[0]));
            players.Of(Ana).Look.SiteSlot = 1;
            Assert.Equal("", SpaceRaceText.Site(View(players, siteTable: "newer").Players[0]));
        }

        [Fact]
        public void NothingSharedYet()
        {
            RaceBoard board = RaceBoard.Compute(RaceFormat.LadderStandard1, RacePlayerRecords.Build(new RivalStandingVerdict[0], Ana,
                new StandingLook { DisplayName = "Ana", SiteSlot = 1 }, null), null);
            var race = new RaceManifest { Calendar = RaceCalendar.Write(GameCalendar.StockKerbin), SiteTableId = RaceFormat.SiteTableKerbinEquator1 };
            SpaceRaceView view = RaceBoardPresentation.Build(board, race, Ana, _ => true);
            Assert.Empty(view.Dates);
            Assert.Equal("", SpaceRaceText.Frontier(view.Players[0]));
            Assert.Equal("0.00 points, 0 firsts", SpaceRaceText.Score(view.Players[0]));
            Assert.Equal("You. Nothing shared yet.", SpaceRaceText.NameHover(view.Players[0], DateTime.UtcNow));
        }

        [Theory]
        [InlineData(-5, "just now")] // the other PC's clock is ahead
        [InlineData(0.5, "just now")]
        [InlineData(1, "1 minute ago")]
        [InlineData(59.9, "59 minutes ago")]
        [InlineData(60, "1 hour ago")]
        [InlineData(1439, "23 hours ago")]
        [InlineData(4320, "3 days ago")]
        public void HowLongAgo(double minutes, string text)
        {
            Assert.Equal(text, SpaceRaceText.Ago(TimeSpan.FromMinutes(minutes)));
        }

        [Fact]
        public void EveryRungOfEveryLadder_HasWords()
        {
            string[] words = Ladder().Select(r => SpaceRaceText.Milestone(r.Id)).ToArray();
            Assert.Equal(words.Distinct(), words);
            Assert.All(words, w => Assert.DoesNotContain("/", w));
            Assert.Contains("Mun: Land or splash down", words);
            Assert.Contains("Reach space", words);
        }

        [Fact]
        public void TheWordsDoNotDependOnThePCsLanguage()
        {
            CultureInfo before = Thread.CurrentThread.CurrentCulture;
            try
            {
                Thread.CurrentThread.CurrentCulture = new CultureInfo("de-DE");
                var players = new BoardFixture().Reached(Ana, "Mun/Orbit", Day(20)).Reached(Bogdan, "Mun/Orbit", Day(20));
                players.Of(Ana).Look.SiteSlot = 2;
                SpaceRaceView view = View(players);
                Assert.Equal("1.00 points, 1 first", SpaceRaceText.Score(view.Players[0]));
                Assert.Equal("site 2, 520 m", SpaceRaceText.Site(view.Players[0]));
                Assert.Contains("1.00 points each.", Hover(view, "Mun/Orbit", Ana));
            }
            finally
            {
                Thread.CurrentThread.CurrentCulture = before;
            }
        }

        // --- the window ---

        [Fact]
        public void OnlyTheRowsInViewAreDrawn()
        {
            Assert.Equal("0-14", Rows(0f, 280f, 5000));
            Assert.Equal("100-114", Rows(2000f, 280f, 5000));
            Assert.Equal("4985-4999", Rows(99700f, 280f, 5000));
            Assert.Equal("0-2", Rows(0f, 280f, 3));
            Assert.Equal("0--1", Rows(0f, 280f, 0));
            Assert.Equal("2-2", Rows(99999f, 280f, 3)); // a list that got shorter
        }

        private static string Rows(float scroll, float height, int count)
        {
            int first, last;
            SpaceRaceColumns.VisibleRows(scroll, height, 20f, count, out first, out last);
            return first + "-" + last;
        }

        [Theory]
        [InlineData(720f, 1)]
        [InlineData(720f, 4)]
        [InlineData(440f, 4)] // the narrowest window
        [InlineData(720f, 0)]
        public void TheColumnsFillTheWidth_AndDoNotOverlap(float width, int players)
        {
            SpaceRaceColumns columns = SpaceRaceColumns.For(width, players);
            Assert.Equal(SpaceRaceColumns.MilestoneWidth, columns.PlayerX(0));
            Assert.True(columns.PlayerX(players) <= columns.PointsX + 0.01f);
            Assert.Equal(width, columns.PointsX + SpaceRaceColumns.PointsWidth);
        }

        // --- whose flights are shown ---

        [Fact]
        public void ARivalIsShown_UntilThePlayerSaysOtherwise()
        {
            Assert.True(RaceShow.IsShown(null, "a"));
            ConfigNode show = RaceShow.With(null, "a", false);
            Assert.False(RaceShow.IsShown(show, "a"));
            Assert.True(RaceShow.IsShown(show, "b"));
            show.AddValue("later", "kept");
            show.AddNode("OTHER").AddValue("x", "1");
            ConfigNode again = RaceShow.With(show, "a", true);
            Assert.True(RaceShow.IsShown(again, "a"));
            Assert.False(RaceShow.IsShown(show, "a")); // a copy
            Assert.Single(again.GetNodes("RIVAL"));
            Assert.Equal("kept", again.GetValue("later"));
            Assert.Equal("1", again.GetNode("OTHER").GetValue("x"));
            again.GetNode("RIVAL").SetValue("show", "maybe");
            Assert.True(RaceShow.IsShown(again, "a"));
        }
    }
}
