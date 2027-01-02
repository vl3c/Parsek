using System;
using System.Collections.Generic;
using System.Linq;
using Parsek.UI.Gallery;
using Xunit;

namespace Parsek.Tests.Race
{
    /// <summary>The words that a date and a player carry in the Space Race window (multiplayer R7-09; design 7.13).</summary>
    public class SpaceRaceTextTests
    {
        private const ClaimStatus NoPoints = ClaimStatus.BadDate | ClaimStatus.Unverified | ClaimStatus.ToolMarked
            | ClaimStatus.UncountedParts | ClaimStatus.AfterSaveMark | ClaimStatus.NotInOrbit;

        private static RaceCellView Cell(ClaimStatus marks, bool timeOfDay = false, double ut = 656045)
        {
            var cell = new RaceCellView { ShowTimeOfDay = timeOfDay };
            cell.Date = new RaceDateView
            {
                Entry = new BoardEntry(new StandingMilestone { UT = ut }) { Marks = marks }, When = RaceDate.Of(ut, GameCalendar.StockKerbin), Others = cell.Others,
            };
            cell.Others.Add(RaceDate.Of(ut * 2, GameCalendar.StockKerbin));
            return cell;
        }

        /// <summary>catches: a reason for 0 points that shows nothing, and a mark on a date that counts.</summary>
        [Fact]
        public void EveryDateWithoutPointsSaysSo_AndOfTheOthersOnlyOneAfterTheEnd()
        {
            foreach (ClaimStatus mark in Enum.GetValues(typeof(ClaimStatus)))
            {
                string word = (mark & NoPoints) != 0 ? "0 points, " : mark == ClaimStatus.AfterTheEnd ? "after the end, " : "";
                Assert.Equal(word + "day 31", SpaceRaceText.Cell(Cell(mark)));
                Assert.Equal(word + "day 31, 2:14:05", SpaceRaceText.Cell(Cell(mark, true)));
            }
        }

        [Fact]
        public void ADateHasOneOfTheWords_AndNoPointsComesFirst()
        {
            Assert.Equal("0 points, day 31", SpaceRaceText.Cell(Cell(NoPoints | ClaimStatus.AfterTheEnd | ClaimStatus.CannotWatchHere)));
            Assert.Equal("after the end, day 31", SpaceRaceText.Cell(Cell(ClaimStatus.AfterTheEnd | ClaimStatus.SeenFirst)));
        }

        /// <summary>catches: the words cut off, or the time of day kept at their cost.</summary>
        [Theory]
        [InlineData(25, "0 points, day 31, 2:14:05", "day 31, 2:14:05")]
        [InlineData(24, "0 points, day 31", "day 31, 2:14:05")]
        [InlineData(15, "0 points", "day 31, 2:14:05")]
        [InlineData(14, "0 points", "day 31")]
        [InlineData(3, "0 points", "day 31")]
        public void WithoutRoom_TheTimeOfDayGoesFirst_AndTheWordsNever(int room, string without, string counts)
        {
            Assert.Equal(without, SpaceRaceText.Cell(Cell(ClaimStatus.ToolMarked, true), t => t.Length <= room));
            Assert.Equal(counts, SpaceRaceText.Cell(Cell(ClaimStatus.None, true), t => t.Length <= room));
        }

        private static RacePlayerBlock Player(bool otherGame, bool filesChanged, bool otherSettings)
        {
            var player = new RacePlayerBlock { DisplayName = "Ana", Frontier = RaceDate.Of(656045, GameCalendar.StockKerbin), FrontierUT = 656045 };
            player.Disclosure.Mods.OtherVersion.Add("Parsek");
            player.Disclosure.Mods.Extra.Add("Scatterer");
            if (otherGame)
                player.Disclosure.ContentDiffers = new[] { RaceDisclosure.DiffersInTree };
            player.Notes.FilesChanged = filesChanged;
            if (otherSettings)
                player.Disclosure.Settings.Add("ReentryHeatScale");
            return player;
        }

        [Theory]
        [InlineData(false, false, false, "", "at day 31", "flown to day 31")]
        [InlineData(false, false, true, "other settings", "day 31, other settings", "flown to day 31, other settings")]
        [InlineData(false, true, true, "files changed", "day 31, files changed", "flown to day 31, files changed")]
        [InlineData(true, true, true, "not scoring", "day 31, not scoring", "flown to day 31, not scoring")]
        public void APlayerHasOneOfTheWords_AndNoneForAModThatChangesNothing(bool otherGame, bool filesChanged, bool otherSettings,
            string word, string inTheTable, string inTheRanking)
        {
            RacePlayerBlock player = Player(otherGame, filesChanged, otherSettings);
            Assert.Equal(word, SpaceRaceText.PlayerWord(player));
            Assert.Equal(inTheTable, SpaceRaceText.Frontier(player));
            Assert.Equal(inTheRanking, SpaceRaceText.FlownTo(player, 40));
            Assert.Equal("Ana", SpaceRaceText.Name(player));
            Assert.Equal("1. Ana", SpaceRaceText.ColumnName(player, 1));
            if (word.Length > 0)
            {
                Assert.Equal(word, SpaceRaceText.Frontier(player, _ => false));
                Assert.Equal(word, SpaceRaceText.FlownTo(player, 40, _ => false));
            }
        }

        /// <summary>catches: a word under a name whose own hover does not explain it.</summary>
        [Fact]
        public void TheHoverOfThatLine_SaysWhy()
        {
            Assert.EndsWith(" Other difficulty settings: reentry heat.", SpaceRaceText.FrontierHover(Player(false, false, true)));
            Assert.Contains(" Files in Ana's folder were changed.", SpaceRaceText.FlownToHover(Player(false, true, true)));
            Assert.Contains(" it has another tech tree.", SpaceRaceText.FlownToHover(Player(true, true, true)));
            RacePlayerBlock all = Player(true, true, true);
            all.Disclosure.Settings.AddRange(RaceDifficulty.Keys);
            Assert.InRange(SpaceRaceText.FlownToHover(all).Length, 1, SpaceRaceText.HoverMost);
        }

        /// <summary>"you" and "not scoring" stand beside a name on every tab; a rival like the others has nothing there.</summary>
        [Fact]
        public void BesideAName_StandsWhoItIs()
        {
            Assert.Equal("", SpaceRaceText.BesideName(Player(false, false, false)));
            Assert.Equal("not scoring", SpaceRaceText.BesideName(Player(true, false, false)));
            RacePlayerBlock own = Player(true, false, false);
            own.IsLocal = true;
            Assert.Equal("you, not scoring", SpaceRaceText.BesideName(own));
            // Where it stands beside the name the line below does not say it again.
            Assert.Equal("you are on day 40", SpaceRaceText.FlownTo(own, 40, null, false));
        }

        // --- the line of a milestone in the columns ---

        [Theory]
        [InlineData(238f, 44f, true, 26f, 0f, 124f, 100f, 0f, true, true)] // name, day, place, points
        [InlineData(238f, 90f, true, 26f, 0f, 100f, 100f, 0f, true, true)] // a day wider than its place
        [InlineData(145f, 0f, true, 26f, 0f, 85f, 0f, 0f, true, true)]
        [InlineData(238f, 44f, false, 0f, 60f, 124f, 100f, 168f, false, false)] // the words in the place of both
        [InlineData(145f, 0f, false, 0f, 60f, 75f, 0f, 75f, false, false)]
        [InlineData(145f, 0f, false, 0f, 76f, 69f, 0f, 69f, false, false)]
        [InlineData(238f, 44f, true, 26f, 90f, 114f, 0f, 114f, false, true)] // after the end: in the place of the day and the 1st
        [InlineData(214f, 0f, true, 26f, 90f, 90f, 0f, 90f, false, true)]
        [InlineData(145f, 0f, true, 26f, 90f, 85f, 0f, 0f, true, true)] // no room beside the name
        public void WhereThePartsOfALineStand(float width, float dayText, bool scores, float placeText, float word, float name, float dayX, float wordX, bool place, bool box)
        {
            SpaceRaceLinePlaces at = SpaceRaceLinePlaces.For(width, dayText, scores, placeText, word);
            Assert.Equal(new object[] { name, dayX, wordX, place, box }, new object[] { at.NameWidth, at.DayX, at.WordX, at.HasPlace, at.HasBox });
        }

        // --- the pictures ---

        [Theory]
        [InlineData("spacerace.board.words", "0 points|after the end")]
        [InlineData("spacerace.board.narrow", "0 points|after the end")]
        [InlineData("spacerace.ranking.words", "0 points|after the end")]
        [InlineData("spacerace.timeline.words", "0 points|after the end")]
        public void ThePicturesOfTheWords_HaveThem(string id, string words)
        {
            GuiMockState state = GuiMockCatalogue.All.Single(s => s.Id == id);
            SpaceRaceView view = state.Build().SpaceRace.View;
            Assert.Equal(words, string.Join("|", GuiMockWitness.DateWordsOf(view, state.Covers)));
            Assert.Equal(new[] { "Bill:", "Bob:files changed", "Jeb:not scoring", "Val:other settings" },
                view.Players.Select(p => SpaceRaceText.Name(p) + ":" + SpaceRaceText.PlayerWord(p)).OrderBy(t => t, StringComparer.Ordinal));
            Assert.False(view.IsFinal);
        }

        /// <summary>The in-game cell asks for the words on screen, and only rows in view are drawn.</summary>
        [Fact]
        public void TheDaysOfThePictureByDay_AreAllInView()
        {
            SpaceRaceView view = GuiMockCatalogue.All.Single(s => s.Id == "spacerace.timeline.words").Build().SpaceRace.View;
            RaceTimeline timeline = RaceTimeline.Build(view, view.Players.Single(p => p.IsLocal).FrontierUT, true, new long[0]);
            Assert.DoesNotContain(timeline.Rows, r => r.RowKind == TimelineRowKind.Span);
            Assert.InRange(timeline.Rows.Sum(r => r.Lines * 20 + 2), 100, 430);
        }

        /// <summary>The table's rows are 20 px high; the title, the tabs, the sentence, the names and the frame take 190 px.</summary>
        private static IEnumerable<RaceLineView> RowsInView(GuiMockState state, SpaceRaceView view)
        {
            return SpaceRaceTableTests.Rows(view, SpaceRaceTab.Milestones).Take((state.RectH - 190) / 20).Where(r => r.Ladder != null).Select(r => r.Ladder);
        }

        [Fact]
        public void TheWordsOfThePicturesOfTheTable_AreInView()
        {
            int seen = 0;
            foreach (GuiMockState state in GuiMockCatalogue.All.Where(s => s.Id.StartsWith("spacerace.board.", StringComparison.Ordinal)))
            {
                SpaceRaceView view = state.Build().SpaceRace.View;
                string[] inView = RowsInView(state, view).Where(l => l.Cells != null).SelectMany(l => l.Cells)
                    .Where(c => c.Date != null).Select(c => SpaceRaceText.DateWord(c.Date.Entry)).ToArray();
                foreach (string word in GuiMockWitness.DateWordsOf(view, state.Covers))
                {
                    Assert.True(inView.Contains(word), state.Id + " shows '" + word + "' below the window");
                    seen++;
                }
            }
            Assert.True(seen >= 4);
        }

        /// <summary>
        /// The game refuses a picture without the texts that tell it from the others, and only rows in view are drawn, so a longer
        /// table needs a higher picture.
        /// </summary>
        [Fact]
        public void WhatThePicturesOfTheTableAreToldApartBy_IsInView()
        {
            var below = new List<string>();
            int seen = 0;
            foreach (GuiMockState state in GuiMockCatalogue.All.Where(s => s.Id.StartsWith("spacerace.board.", StringComparison.Ordinal)))
            {
                GuiMockPayload payload = state.Build();
                Func<IEnumerable<RaceLineView>, string[]> texts = lines => GuiMockWitness.SpaceRaceTexts(payload.SpaceRace, lines).Select(t => t.Value).ToArray();
                string[] all = texts(payload.SpaceRace.View.Lines), inView = texts(RowsInView(state, payload.SpaceRace.View));
                foreach (string witness in GuiMockWitness.Expected(payload, state.Tab, state.Covers).Where(all.Contains))
                {
                    seen++;
                    if (!inView.Contains(witness))
                        below.Add(state.Id + ": " + witness);
                }
            }
            Assert.True(below.Count == 0, "below the window: " + string.Join(", ", below));
            Assert.True(seen >= 10, seen + " texts");
        }

        /// <summary>catches: a one-letter mark that comes back into a text of the window.</summary>
        [Fact]
        public void NoTextOfTheWindowEndsInASingleSign()
        {
            var texts = new List<string>();
            foreach (GuiMockState state in GuiMockCatalogue.ForWindow(GuiMockSession.SpaceRaceWindow))
            {
                SpaceRaceView view = state.Build().SpaceRace.View;
                texts.AddRange(view.Lines.Where(l => l.Cells != null).SelectMany(l => l.Cells).Where(c => c.Date != null).Select(c => SpaceRaceText.Cell(c)));
                texts.AddRange(view.Players.Select(p => SpaceRaceText.ColumnName(p, 0)));
            }
            Assert.True(texts.Count > 100);
            Assert.All(texts, t => Assert.Matches("^((0 points|after the end), )?(day [0-9]+(, [0-9]+:[0-9]{2}:[0-9]{2})?|unknown day)$|^[A-Za-z]+$", t));
        }
    }
}
