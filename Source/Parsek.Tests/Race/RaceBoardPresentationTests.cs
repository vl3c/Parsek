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
            return SpaceRaceText.CellHover(view, CellOf(view, milestone, player), RivalFlightSight.None);
        }

        // --- dates ---

        [Theory]
        [InlineData(0, "day 1, 0:00:00")]
        [InlineData(21599.9, "day 1, 5:59:59")]
        [InlineData(21600, "day 2, 0:00:00")]
        [InlineData(656045.9, "day 31, 2:14:05")]
        [InlineData(9201600, "day 427, 0:00:00")] // no year
        [InlineData(-1, "unknown day")]
        [InlineData(double.NaN, "unknown day")]
        [InlineData(double.PositiveInfinity, "unknown day")]
        [InlineData(FarAway, "unknown day")]
        public void ADateIsADayAndATimeOfTheRacesCalendar(double ut, string text)
        {
            Assert.Equal(text, RaceText.DayAndTime(RaceDate.Of(ut, GameCalendar.StockKerbin)));
        }

        [Fact]
        public void AnEarthRace_HasEarthDays()
        {
            Assert.Equal("day 2, 0:00:01", RaceText.DayAndTime(RaceDate.Of(86401, GameCalendar.StockEarth)));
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
            Assert.Equal("Ana, day 20, 1:00:00. 1st: 25 points. A game day is 6 hours.", Hover(view, "Mun/Orbit", Ana));
            Assert.Equal("Bogdan, day 20, 1:01:00. 2nd: 19 points. A game day is 6 hours.", Hover(view, "Mun/Orbit", Bogdan));
        }

        [Fact]
        public void ASharedFirst_NamesTheOthers()
        {
            SpaceRaceView view = View(new BoardFixture().Reached(Ana, "ReachedSpace", 500).Reached(Bogdan, "ReachedSpace", 500.5)
                .Reached(Carol, "ReachedSpace", 500.9));
            Assert.Equal("Bogdan, day 1, 0:08:20. 1st in the same second as Ana and Carol: 12 points each. A game day is 6 hours.",
                Hover(view, "ReachedSpace", Bogdan));
            Assert.All(new[] { Ana, Bogdan, Carol }, p => Assert.True(CellOf(view, "ReachedSpace", p).Date.Holds));
        }

        [Fact]
        public void TheOtherDatesOfAPlayer_AreNamedInTheHover_TheFirstThree()
        {
            var players = new BoardFixture();
            foreach (int day in new[] { 60, 31, 55, 40, 70 })
                players.Reached(Ana, "Mun/Landing", Day(day));
            SpaceRaceView view = View(players);
            Assert.Equal("day 31", Text(view, "Mun/Landing", Ana));
            Assert.Contains(" Also on day 40, day 55, day 60 and 1 more.", Hover(view, "Mun/Landing", Ana));
        }

        [Fact]
        public void ADateThatDoesNotCount_SaysSo_AndTheHoverSaysWhy()
        {
            var players = new BoardFixture { Bodies = new[] { "Kerbin" } };
            players.Claims(Ana, "Kerbin/Orbit", Day(3), null).Claims(Bogdan, "Kerbin/Orbit", FarAway, null)
                .Reached(Bogdan, "Mun/Orbit", Day(4));
            SpaceRaceView view = View(players);
            Assert.Equal("0 points, day 3", Text(view, "Kerbin/Orbit", Ana));
            Assert.Contains("0 points: no flight was recorded then.", Hover(view, "Kerbin/Orbit", Ana));
            Assert.False(CellOf(view, "Kerbin/Orbit", Ana).Date.Holds);
            Assert.Equal("0 points, unknown day", Text(view, "Kerbin/Orbit", Bogdan));
            Assert.StartsWith("Bogdan, unknown day. 0 points: ", Hover(view, "Kerbin/Orbit", Bogdan));
            Assert.Equal("day 4", Text(view, "Mun/Orbit", Bogdan));
            Assert.Contains("You cannot watch it: your game does not have this planet or moon.", Hover(view, "Mun/Orbit", Bogdan));
        }

        [Fact]
        public void ADockingOnTheGround_SaysThatItCountsInOrbitOnly()
        {
            SpaceRaceView view = View(new BoardFixture().Reached(Ana, "Kerbin/Docking", Day(3)).Reached(Bogdan, "Kerbin/Docking", Day(4)).InOrbit(Bogdan));
            Assert.Equal("0 points, day 3", Text(view, "Kerbin/Docking", Ana));
            Assert.Equal("Ana, day 3, 1:00:00. 0 points: a docking counts in orbit only. A game day is 6 hours.", Hover(view, "Kerbin/Docking", Ana));
            Assert.Equal("day 4", Text(view, "Kerbin/Docking", Bogdan));
            Assert.Contains("1st: 5 points.", Hover(view, "Kerbin/Docking", Bogdan));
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

        // --- how to see the flight ---

        [Theory]
        [InlineData(true, 5, RivalFlightSight.FliesLater, "It flies on day 20.")]
        [InlineData(false, 5, RivalFlightSight.FliesLater, "It flies on day 20.")]
        [InlineData(true, 20, RivalFlightSight.FlyingNow, "Flying now: look for it on the map.")]
        [InlineData(false, 20, RivalFlightSight.FlyingInFlight, "Flying now: in a flight, look for it on the map.")]
        [InlineData(true, 21, RivalFlightSight.FlewBefore, "Rewind, or rewatch one of your flights from day 20, to see it.")]
        [InlineData(false, 21, RivalFlightSight.FlewBefore, "Rewind, or rewatch one of your flights from day 20, to see it.")]
        public void ARivalsFlight_FliesLaterNowOrBefore(bool inFlight, int day, object sight, string sentence)
        {
            SpaceRaceView view = View(new BoardFixture().Reached(Bogdan, "Mun/Orbit", Day(20)));
            RaceDateView date = CellOf(view, "Mun/Orbit", Bogdan).Date;
            RivalFlightSight seen = WatchCellDecision.Decide(date, view.Players[date.Player], inFlight, Day(day));
            Assert.Equal((RivalFlightSight)sight, seen);
            Assert.Equal(sentence, SpaceRaceText.SightSentence(seen, date.FlightDay));
            Assert.EndsWith("points. " + sentence + " A game day is 6 hours.", SpaceRaceText.DateHover(view, date, seen));
            Assert.StartsWith("Bogdan, Mun orbit, day 20, 1:00:00. ", SpaceRaceText.DateHover(view, date, seen));
        }

        [Fact]
        public void NothingToSee()
        {
            var players = new BoardFixture { Bodies = new[] { "Kerbin" } }.Reached(Ana, "Kerbin/Orbit", Day(3))
                .Reached(Bogdan, "Kerbin/Orbit", Day(4)).Reached(Bogdan, "Mun/Orbit", Day(5)).Claims(Bogdan, "Kerbin/Orbit", Day(1), "gone")
                .Claims(Bogdan, "ReachedSpace", Day(1), null).Flew(Bogdan, "bad", "bad", double.NaN, Day(9)).Claims(Bogdan, "Minmus/Orbit", Day(6), "bad");
            Assert.Equal(new[] { "ana Kerbin/Orbit", "bogdan Kerbin/Orbit", "bogdan Mun/Orbit", "bogdan Minmus/Orbit", "bogdan ReachedSpace" }.OrderBy(x => x),
                Unseen(View(players), true).Distinct().OrderBy(x => x));
            Assert.Equal(View(players).Dates.Count, Unseen(View(players, isShown: _ => false), true).Count());
        }

        /// <summary>The dates nothing is said of, except the one flight of Bogdan's that can be seen.</summary>
        private static IEnumerable<string> Unseen(SpaceRaceView view, bool inFlight)
        {
            return view.Dates.Where(d => WatchCellDecision.Decide(d, view.Players[d.Player], inFlight, Day(9)) == RivalFlightSight.None)
                .Select(d => view.Players[d.Player].PlayerId + " " + d.Row.LadderRow.Id);
        }

        [Theory]
        [InlineData(null, SpaceRaceText.NoBoard)]
        [InlineData("a-newer-ladder", SpaceRaceText.NoBoard)]
        [InlineData(RaceFormat.LadderStandard1, SpaceRaceText.NoBoardYet)]
        public void NoBoard_SaysWhy(string ladder, string says)
        {
            Assert.Equal(says, SpaceRaceText.WhyNoBoard(ladder == null ? null : new RaceManifest { LadderId = ladder }));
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
            Assert.Equal("22 points, 1 first place", SpaceRaceText.Score(ana));
            Assert.Equal("at day 61", SpaceRaceText.Frontier(ana));
            Assert.Equal("space center 3, 520 m", SpaceRaceText.Site(ana));
            Assert.Equal(3, ana.Look);
            Assert.False(ana.FlightsShown);
            Assert.StartsWith("KSC, ", SpaceRaceText.Site(own));
            Assert.True(own.IsLocal && own.FlightsShown);
            var now = new DateTime(2026, 12, 22, 11, 0, 0, DateTimeKind.Utc);
            Assert.Equal("Synced 2 days ago. Tick to see Ana's flights after the next loading screen.", SpaceRaceText.NameHover(ana, now));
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
            var race = new RaceManifest { LadderId = RaceFormat.LadderStandard1, Calendar = RaceCalendar.Write(GameCalendar.StockKerbin),
                SiteTableId = RaceFormat.SiteTableKerbinEquator1 };
            RaceBoard board = RaceBoard.Compute(race, RacePlayerRecords.Build(new RivalStandingVerdict[0], Ana,
                new StandingLook { DisplayName = "Ana", SiteSlot = 1 }, null), null);
            SpaceRaceView view = RaceBoardPresentation.Build(board, race, Ana, _ => true);
            Assert.Empty(view.Dates);
            Assert.Equal("", SpaceRaceText.Frontier(view.Players[0]));
            Assert.Equal("0 points, 0 first places", SpaceRaceText.Score(view.Players[0]));
            Assert.Equal("You. Nothing in your folder yet.", SpaceRaceText.NameHover(view.Players[0], DateTime.UtcNow));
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
            string[] words = Ladder().Select(r => MilestoneWords.WithWorld(r.Id)).ToArray();
            Assert.Equal(words.Distinct(), words);
            Assert.All(words, w => Assert.DoesNotContain("/", w));
            Assert.Contains("Mun landing", words);
            Assert.Contains("Reach space", words);
            Assert.Contains("Docking", words);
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
                Assert.Equal("22 points, 1 first place", SpaceRaceText.Score(view.Players[0]));
                Assert.Equal("space center 3, 520 m", SpaceRaceText.Site(view.Players[0]));
                Assert.Contains("22 points each.", Hover(view, "Mun/Orbit", Ana));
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
        [InlineData(860f, 1)]
        [InlineData(860f, 4)]
        [InlineData(440f, 4)] // the narrowest window
        [InlineData(720f, 0)]
        public void TheColumnsFillTheWidth_AndDoNotOverlap(float width, int players)
        {
            SpaceRaceColumns columns = SpaceRaceColumns.For(width, players);
            Assert.Equal(SpaceRaceColumns.MilestoneWidth, columns.PlayerX(0));
            Assert.True(columns.PlayerX(players) <= columns.PointsX + 0.01f);
            Assert.Equal(width, columns.PointsX + SpaceRaceColumns.PointsWidth);
        }

        [Theory]
        [InlineData("Bill", 50f, "Bill")]
        [InlineData("Jebediah the Third", 130f, "Jebediah t...")]
        [InlineData("Jebediah the Third", 120f, "Jebediah...")] // no space before the dots
        [InlineData("Jebediah", 10f, "...")]
        public void ANameTooLongForItsColumn_EndsInDots(string name, float width, string shown)
        {
            Assert.Equal(shown, SpaceRaceColumns.Shortened(name, width, t => t.Length * 10f));
        }

        // --- whose flights are shown ---

        [Fact]
        public void ARivalIsShown_UntilThePlayerSaysOtherwise()
        {
            string a = InMemoryRaceFolder.PlayerId('a');
            Assert.Empty(RaceManifestCodec.ReadHiddenRivals(null));
            ConfigNode show = RaceShow.With(null, a, RaceManifestCodec.KeyShow, false);
            Assert.Equal(new[] { a }, RaceManifestCodec.ReadHiddenRivals(show));
            show.AddValue("later", "kept");
            show.AddNode("OTHER").AddValue("x", "1");
            ConfigNode again = RaceShow.With(show, a, RaceManifestCodec.KeyShow, true);
            Assert.Empty(RaceManifestCodec.ReadHiddenRivals(again));
            Assert.Equal(new[] { a }, RaceManifestCodec.ReadHiddenRivals(show)); // a copy
            Assert.Single(again.GetNodes("RIVAL"));
            Assert.Equal("kept", again.GetValue("later"));
            Assert.Equal("1", again.GetNode("OTHER").GetValue("x"));
            again.GetNode("RIVAL").SetValue("show", "maybe");
            Assert.Empty(RaceManifestCodec.ReadHiddenRivals(again));
        }

        // ------ the filter buttons of the map ------

        [Fact]
        public void TheFilterButtonAndTheWindowsSwitch_AreKeptSideBySide()
        {
            string a = InMemoryRaceFolder.PlayerId('a');
            ConfigNode show = RaceShow.With(null, a, RaceManifestCodec.KeyOnMap, false);
            Assert.Equal(new[] { a }, RaceManifestCodec.ReadRivalsOffMap(show));
            Assert.Empty(RaceManifestCodec.ReadHiddenRivals(show));
            show = RaceShow.With(show, a, RaceManifestCodec.KeyShow, false);
            Assert.Equal(new[] { a }, RaceManifestCodec.ReadRivalsOffMap(show));
            Assert.Equal(new[] { a }, RaceManifestCodec.ReadHiddenRivals(show));
            show = RaceShow.With(show, a, RaceManifestCodec.KeyOnMap, true);
            Assert.Empty(RaceManifestCodec.ReadRivalsOffMap(show));
            Assert.Equal(new[] { a }, RaceManifestCodec.ReadHiddenRivals(show));
            Assert.Equal(3, Assert.Single(show.GetNodes("RIVAL")).CountValues);
        }

        [Theory]
        [InlineData("", "a", "a")]
        [InlineData("a", "a", "")]
        [InlineData("b", "a", "ab")]
        public void ALeftClick_TurnsOneRivalOver(string off, string clicked, string then)
        {
            Assert.Equal(then, Off(RivalMapFilter.Toggled(Ids(off), clicked)));
        }

        [Theory]
        [InlineData("abc", "", "a", "bc")]
        [InlineData("abc", "bc", "a", "")] // alone already: all of them
        [InlineData("abc", "a", "a", "bc")]
        [InlineData("abc", "abc", "a", "bc")]
        [InlineData("a", "", "a", "")]
        [InlineData("a", "a", "a", "")]
        [InlineData("ab", "bx", "a", "x")] // x is hidden in the window: its choice stays
        public void ARightClick_LeavesOneRivalAlone_AndTheNextBringsAllBack(string all, string off, string clicked, string then)
        {
            Assert.Equal(then, Off(RivalMapFilter.Alone(Ids(all), Ids(off), clicked)));
        }

        private static string[] Ids(string letters) => letters.Select(c => c.ToString()).ToArray();

        private static string Off(ICollection<string> ids) => string.Concat(ids.OrderBy(id => id, StringComparer.Ordinal));

        // Stock's tooltip passes its text through Localizer.Format and reads rich text.
        [Theory]
        [InlineData("Ana", true, "Ana")]
        [InlineData("Ana", false, "Ana: hidden in the Space Race window")]
        [InlineData("<b>Al", true, "<\u200Bb>Al")]
        [InlineData("a\\new", true, "a\\\u200Bnew")]
        [InlineData("#1", true, "\u200B#1")]
        public void TheHover_IsTheNameAsItWasTyped(string name, bool shown, string hover)
        {
            Assert.Equal(hover, RivalMapFilter.Hover(name, shown));
        }

        // --- the end (R6-07) ---

        private static readonly DateTime End = new DateTime(2027, 1, 10, 20, 0, 0, DateTimeKind.Utc);

        [Theory]
        [InlineData(12 * 1440 + 4 * 60 + 59, "12d 4h left")]
        [InlineData(1440, "1d 0h left")]
        [InlineData(1439, "23h 59m left")]
        [InlineData(59.9, "59m left")]
        [InlineData(0.5, "less than 1m left")]
        [InlineData(0, "Ended")]
        [InlineData(-999999, "Ended")]
        public void TheTimeLeft_IsRealTime(double minutes, string text)
        {
            Assert.Equal(text, SpaceRaceText.TimeLeft(new SpaceRaceView { End = End }, End.AddMinutes(-minutes)));
            Assert.Equal("", SpaceRaceText.TimeLeft(new SpaceRaceView(), End.AddMinutes(-minutes)));
        }

        [Fact]
        public void AfterTheEnd_TheWindowShowsTheFinalBoard_OrTheOneOfNow()
        {
            BoardFixture then = new BoardFixture().Reached(Ana, "Mun/Landing", Day(42));
            then.Of(Bogdan).Seq = 1;
            List<RacePlayerRecord> players = then.Board().Players.ToList();
            foreach (RacePlayerRecord player in players)
                player.BeforeEnd = player.Applied;
            var race = new RaceManifest
            {
                LadderId = RaceFormat.LadderStandard1, EndRealTime = End, Calendar = RaceCalendar.Write(GameCalendar.StockKerbin),
                SiteTableId = RaceFormat.SiteTableKerbinEquator1,
            };
            List<RaceFinal> final = RaceFinals.All(race, players, null, End);
            RaceBoard now = new BoardFixture().Reached(Ana, "Mun/Landing", Day(42)).Reached(Bogdan, "Mun/Landing", Day(20)).Board();

            SpaceRaceView shown = RaceBoardPresentation.Build(now, race, Ana, _ => true, final);
            Assert.True(shown.IsFinal);
            Assert.Equal("day 42", Text(shown, "Mun/Landing", Ana));
            Assert.Equal("", Text(shown, "Mun/Landing", Bogdan));
            Assert.Equal("Final", SpaceRaceText.TimeLeft(shown, End));
            Assert.Equal("Ana wins with 31 points.", SpaceRaceText.Winner(shown));

            shown = RaceBoardPresentation.Build(now, race, Ana, _ => true, final, null, 0);
            Assert.False(shown.IsFinal);
            Assert.Equal("day 20", Text(shown, "Mun/Landing", Bogdan));
            Assert.Equal("Ana wins with 31 points.", SpaceRaceText.Winner(shown));

            shown = RaceBoardPresentation.Build(now, race, Ana, _ => true);
            Assert.False(shown.IsFinal);
            Assert.Null(shown.Winners);
        }

        [Fact]
        public void TheWinners_AreNamed()
        {
            var view = new SpaceRaceView();
            var winners = new List<RacePlayerBlock>();
            view.Stages.Add(new RaceStageView { Stage = 1, IsSettled = true, Winners = winners });
            Assert.Equal("Nobody has points.", SpaceRaceText.Winner(view));
            foreach (string name in new[] { "Ana", "Carol", "Dan <3" })
                winners.Add(new RacePlayerBlock { DisplayName = name, Gained = RacePoints.FromWhole(19).Share(2) });
            Assert.Equal("Joint winners: Ana, Carol and Dan <3, 9.50 points each.", SpaceRaceText.Winner(view));
        }
    }
}
