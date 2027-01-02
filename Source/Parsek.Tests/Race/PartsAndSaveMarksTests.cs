using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using Parsek.TestCommands;
using Parsek.Tests.Generators;
using Xunit;
using static Parsek.Tests.Race.BoardFixture;

namespace Parsek.Tests.Race
{
    /// <summary>
    /// Dates that do not score by what flew or by what was done to the save, and what the window says of a game that
    /// is not the race's (multiplayer R6-12; design 7.2, 7.8, 7.12, 7.13): rows T15 and T16 of the plan's table.
    /// </summary>
    [Collection("Sequential")]
    public class PartsAndSaveMarksTests : IDisposable
    {
        private const string Landing = "Mun/Landing", Orbit = "Mun/Orbit";
        private const string AnaLands = "Mun/Landing: Ana @414000 31.00", BogdanLands = "Mun/Landing: Bogdan @241200 31.00";

        public void Dispose()
        {
            RaceContentTables.ExtraForTesting = null;
        }

        /// <summary>Bogdan lands on day 12 and Ana on day 20.</summary>
        private static BoardFixture Race(params StandingMark[] partsOfBogdan)
        {
            BoardFixture race = new BoardFixture().Reached(Ana, Landing, Day(20)).Reached(Bogdan, Landing, Day(12));
            race.Of(Bogdan).Recordings.Last().Uncounted.AddRange(partsOfBogdan);
            return race;
        }

        private static StandingMark Mark(string kind, string detail, double ut)
        {
            return new StandingMark { MarkKind = kind, Detail = detail, UT = ut };
        }

        private static SpaceRaceView View(BoardFixture players)
        {
            var race = new RaceManifest { Calendar = RaceCalendar.Write(GameCalendar.StockKerbin), SiteTableId = RaceFormat.SiteTableKerbinEquator1 };
            return RaceBoardPresentation.Build(players.Board(), race, Ana, _ => true);
        }

        /// <summary>A player's cell and its hover.</summary>
        private static string Says(SpaceRaceView view, string player, string milestone = Landing)
        {
            RaceCellView cell = view.Lines.Single(l => l.Row != null && l.Row.LadderRow.Id == milestone)
                .Cells[view.Players.FindIndex(p => p.PlayerId == player)];
            string hover = SpaceRaceText.CellHover(view, cell, RivalFlightSight.None);
            Assert.InRange(hover.Length, 1, SpaceRaceText.HoverMost);
            return SpaceRaceText.Cell(cell) + " | " + hover;
        }

        // ------------------------------------------------------------------ parts

        /// <summary>T15.</summary>
        [Theory]
        [InlineData("outside", 10, false)]
        [InlineData("changed", 10, false)]
        [InlineData("a newer reason", 10, false)]
        [InlineData("outside", 12, false)] // the same second
        [InlineData("outside", 13, true)] // taken on after the landing
        public void APartThatDoesNotCount_TakesTheDatesFromItsOwnOn(string why, int day, bool scores)
        {
            BoardFixture race = Race(Mark(why, "mod.engine", Day(day)));
            Assert.Equal(scores ? BogdanLands : AnaLands, Held(race.Board()));
            // Counted as it is stated where nobody can check it.
            race.Of(Bogdan).FormatClass = RaceFormatClass.Newer;
            Assert.Equal(scores ? BogdanLands : AnaLands, Held(race.Board()));
        }

        [Fact]
        public void OnlyTheFlightThatTheDateNames_IsLookedAt()
        {
            BoardFixture race = Race();
            race.Flew(Bogdan, "other", "other-tree", 0, Day(30)).Of(Bogdan).Recordings.Last().Uncounted.Add(Mark("outside", "mod.engine", 1));
            race.Claims(Bogdan, Orbit, Day(11), null);
            Assert.Equal(BogdanLands, Held(race.Board()));
        }

        /// <summary>The parts come from another PC, in any order.</summary>
        [Fact]
        public void TheEarliestPartDecides_WhereverItStands()
        {
            Assert.Equal(AnaLands, Held(Race(Mark("outside", "late", Day(40)), Mark("outside", "early", Day(5))).Board()));
        }

        [Fact]
        public void ADateWithoutPoints_BlocksNobodyUnderNoRetakes()
        {
            BoardFixture race = Race(Mark("outside", "mod.engine", Day(10)));
            race.NoRetakes = true;
            race.Of(Bogdan).Seq = 4;
            race.Saw(Ana, 1, Bogdan, 4);
            Assert.Equal(AnaLands, Held(race.Board()));
            Assert.Equal(0, race.Board().CountOf(ClaimStatus.SeenFirst));
        }

        [Fact]
        public void TheHoverNamesTheParts_ThereWereByThen()
        {
            Assert.Equal("0 points, day 12 | Mun landing: Bogdan, day 12, 1:00:00. 0 points: flown with parts outside this game's list: a, b or more. "
                    + "0 points: flown with parts with changed values: c or more. A game day is 6 hours.",
                Says(View(Race(Mark("outside", "a", 1), Mark("outside", "b", 2), Mark("changed", "c", 3), Mark("outside", "d", Day(13)))), Bogdan));
        }

        [Fact]
        public void ThousandsOfParts_AreNamedAsFarAsTheyFit_AndCounted()
        {
            StandingMark[] many = Enumerable.Range(1000, 5000).Select(i => Mark(i % 2 == 0 ? "outside" : "changed", "some.long.part.name." + i, 1)).ToArray();
            string says = Says(View(Race(many)), Bogdan);
            Assert.Contains("list: some.long.part.name.1000, some.long.part.name.1002, some.long.part.name.1004, some.long.part.name.1006, some.long.part.name.1008 and 2495 or more.", says);
            Assert.Contains("values: 2500 or more.", says);
        }

        // ------------------------------------------------------------------ save marks

        /// <summary>T16.</summary>
        [Fact]
        public void ASaveMark_TakesEveryDateFromItsOwnOn_AndNoneBefore()
        {
            BoardFixture race = new BoardFixture().Reached(Bogdan, Orbit, Day(12)).Reached(Bogdan, Landing, Day(18)).Reached(Ana, Landing, Day(25));
            race.Of(Bogdan).SaveMarks.Add(Mark("a debug kind", "later", Day(30)));
            race.Of(Bogdan).SaveMarks.Add(Mark(FactCapture.ResearchUnderOtherTree, "heavyRocketry", Day(15)));
            Assert.Equal("Mun/Orbit: Bogdan @241200 25.00; Mun/Landing: Ana @522000 31.00", Held(race.Board()));
            SpaceRaceView view = View(race);
            Assert.Equal("0 points, day 18 | Mun landing: Bogdan, day 18, 1:00:00. 0 points: after research under another tech tree on day 15. A game day is 6 hours.",
                Says(view, Bogdan));
            Assert.Equal("", SpaceRaceText.PlayerWord(view.Players[1]));
            Assert.Equal("Nothing synced yet. Tick to see Bogdan's flights after the next loading screen. "
                + "Nothing scores from day 15 on: research under another tech tree.", NameHoverUnshared(view.Players[1]));
            race.Of(Bogdan).SaveMarks.RemoveAt(1);
            race.Reached(Bogdan, "Mun/ReturnFromSurface", Day(31));
            Assert.Contains("0 points, day 31 | Home from Mun surface: Bogdan, day 31, 1:00:00. 0 points: after a debug action outside a flight on day 30.",
                Says(View(race), Bogdan, "Mun/ReturnFromSurface"));
        }

        private static string NameHoverUnshared(RacePlayerBlock player)
        {
            player.SharedAt = null;
            return SpaceRaceText.NameHover(player, DateTime.UtcNow);
        }

        [Fact]
        public void EveryReason_IsSaid()
        {
            BoardFixture race = Race(Mark("outside", "mod.engine", Day(10))).With(Bogdan, ToolKind.GravityHack, Day(9));
            race.Of(Bogdan).SaveMarks.Add(Mark(FactCapture.ResearchUnderOtherTree, "n", Day(8)));
            string says = Says(View(race), Bogdan);
            Assert.StartsWith("0 points, day 12 | ", says);
            Assert.Contains("0 points: flown with changed gravity. 0 points: after research under another tech tree on day 8."
                + " 0 points: flown with parts outside this game's list: mod.engine.", says);
        }

        [Theory]
        [InlineData("tree", "another tech tree")]
        [InlineData("physics", "other physics settings")]
        [InlineData("planets", "other planets")]
        public void AFlightOfAnotherInstall_SaysWhatDiffered(string detail, string words)
        {
            BoardFixture race = Race();
            race.Of(Bogdan).Recordings.Last().Tools.Add(Mark(nameof(ToolKind.ContentDiffers), detail, Day(11)));
            Assert.Equal(AnaLands, Held(race.Board()));
            Assert.Contains("0 points: flown with " + words + ".", Says(View(race), Bogdan));
        }

        [Fact]
        public void TheAutomationSeam_NamesBoth()
        {
            BoardFixture race = Race(Mark("outside", "mod.engine", Day(10)), Mark("changed", "tank", Day(10)), Mark("outside", "late", Day(40)));
            race.Of(Bogdan).SaveMarks.Add(Mark("k", "d", 7.5));
            Assert.EndsWith(" marks='bogdan@241200:parts:mod.engine,tank=changed bogdan@241200:save-mark:k@7.5' later=none",
                TestCommandBoardReadback.LogLines(TestCommandBoardReadback.BuildPayload(race.Board(), null), ListHandlesKind.Board).Last());
        }

        // ------------------------------------------------------------------ a game that is not the race's

        [Theory]
        [InlineData("tree", true, "another tech tree")]
        [InlineData("physics,planets,parts", true, "other physics settings, other planets, changed part values")]
        [InlineData("parts", false, "changed part values")] // only a flight with one of them does not score
        [InlineData("something newer", true, "another KSP")]
        [InlineData(null, false, null)]
        public void AGameThatDiffers_IsNotScoring(string differs, bool notScoring, string words)
        {
            BoardFixture race = Race();
            race.Of(Bogdan).FrontierUT = Day(61);
            race.Of(Bogdan).Game.ContentDiffers = differs;
            Assert.Equal(BogdanLands, Held(race.Board()));
            RacePlayerBlock player = View(race).Players[1];
            Assert.Equal(notScoring ? "day 61, not scoring" : "at day 61", SpaceRaceText.Frontier(player));
            Assert.Equal("How far the player's own game has come."
                + (notScoring ? " Flights recorded in it now get 0 points: it has " + words + "." : ""), SpaceRaceText.FrontierHover(player));
            Assert.Equal(notScoring ? "not scoring" : "", SpaceRaceText.PlayerWord(player));
            Assert.EndsWith(words != null ? " Has " + words + "." : " after the next loading screen.", NameHoverUnshared(player));
            player.Frontier = default(RaceDate);
            Assert.Equal(notScoring ? "not scoring" : "", SpaceRaceText.Frontier(player));
        }

        /// <summary>Nothing that such a game records from now on can score, so its player reads like one with another install.</summary>
        [Fact]
        public void AGameThatHasComeToItsSaveMark_IsNotScoring()
        {
            BoardFixture race = Race();
            race.Of(Bogdan).SaveMarks.Add(Mark(FactCapture.ResearchUnderOtherTree, "n", Day(61)));
            race.Of(Bogdan).FrontierUT = Day(61) - 1;
            RacePlayerBlock player = View(race).Players[1];
            Assert.DoesNotContain("not scoring", SpaceRaceText.Frontier(player));
            Assert.Equal(SpaceRaceText.FrontierIs, SpaceRaceText.FrontierHover(player));
            race.Of(Bogdan).FrontierUT = Day(61);
            player = View(race).Players[1];
            Assert.Equal("day 61, not scoring", SpaceRaceText.Frontier(player));
            Assert.Equal("How far the player's own game has come. Nothing scores from day 61 on: research under another tech tree.",
                SpaceRaceText.FrontierHover(player));
            race.Of(Bogdan).Game.ContentDiffers = "tree";
            Assert.Equal("How far the player's own game has come. Flights recorded in it now get 0 points: it has another tech tree."
                + " Nothing scores from day 61 on: research under another tech tree.", SpaceRaceText.FrontierHover(View(race).Players[1]));
        }

        /// <summary>A file can say anything.</summary>
        [Fact]
        public void AnyNumberOfDifferences_FitsTheStrip()
        {
            BoardFixture race = Race();
            race.Of(Bogdan).Game.ContentDiffers = "tree,physics,planets,parts," + string.Join(",", Enumerable.Range(0, 60)) + ",,";
            race.Of(Bogdan).SaveMarks.Add(Mark(new string('k', 500), new string('d', 500), 1e14));
            RacePlayerBlock player = View(race).Players[1];
            Assert.InRange(SpaceRaceText.FrontierHover(player).Length, 1, SpaceRaceText.HoverMost);
            Assert.InRange(SpaceRaceText.NameHover(player, DateTime.UtcNow).Length, 1, SpaceRaceText.HoverMost);
        }

        // ------------------------------------------------------------------ the installed parts

        private static IReadOnlyList<string> Installed(string table, RaceContentDiff diff, params string[] names)
        {
            RaceContentTables.ExtraForTesting = SyntheticRaceContent.Table();
            return RaceRuntime.UncountedOf(table, new[] { RacePartSets.MakingHistory },
                () => names.Select(n => new FlownPart { Name = n.TrimEnd('!'), Title = "The " + n, IsClamp = n.EndsWith("!") }).ToList(), () => diff);
        }

        [Fact]
        public void TheInstalledPartsThatDoNotCount_AreListedByTitle()
        {
            var diff = new RaceContentDiff();
            diff.Changed.Add("probeCore");
            Assert.Equal(new[] { "The mod_a", "The mod_b", "The probeCore" },
                Installed(SyntheticRaceContent.TableId, diff, "mod_b", "liquidEngineT91", "probeCore", "mod_a", "clamp!"));
            // No table: nothing can be said, and nothing is asked of the install.
            Assert.Empty(RaceRuntime.UncountedOf(null, null, null, null));
        }

        [Fact]
        public void TheHeaderCountsThem_AndTheHoverNamesTheFirstTen()
        {
            Assert.Equal("", SpaceRaceText.UncountedInstalled(new string[0]));
            Assert.Equal("", SpaceRaceText.UncountedInstalledHover(new string[0]));
            Assert.Equal("1 part does not count", SpaceRaceText.UncountedInstalled(new[] { "A" }));
            string[] twelve = Enumerable.Range(1, 12).Select(i => "Part " + i).ToArray();
            Assert.Equal("12 parts do not count", SpaceRaceText.UncountedInstalled(twelve));
            Assert.Equal("Installed here, and a flight with one gets 0 points: Part 1, Part 2, Part 3, Part 4, Part 5, Part 6, Part 7, Part 8, Part 9, Part 10 and 2 more.",
                SpaceRaceText.UncountedInstalledHover(twelve));
            Assert.InRange(SpaceRaceText.UncountedInstalledHover(Enumerable.Repeat(new string('W', 64), 3000).ToArray()).Length, 60, SpaceRaceText.HoverMost);
        }

        [Fact]
        public void TheWordsDoNotDependOnThePCsLanguage()
        {
            CultureInfo before = Thread.CurrentThread.CurrentCulture;
            try
            {
                Thread.CurrentThread.CurrentCulture = new CultureInfo("de-DE");
                TheHeaderCountsThem_AndTheHoverNamesTheFirstTen();
                TheHoverNamesTheParts_ThereWereByThen();
                ASaveMark_TakesEveryDateFromItsOwnOn_AndNoneBefore();
                TheAutomationSeam_NamesBoth();
            }
            finally
            {
                Thread.CurrentThread.CurrentCulture = before;
            }
        }
    }
}
