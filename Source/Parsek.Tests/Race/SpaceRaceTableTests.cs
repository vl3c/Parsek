using System;
using System.Collections.Generic;
using System.Linq;
using Parsek.UI.Gallery;
using Xunit;
using static Parsek.Tests.Race.BoardFixture;

namespace Parsek.Tests.Race
{
    /// <summary>The rows and the words of the Milestones, Statistics and Records tabs (multiplayer R9-05; design 7.13).</summary>
    public class SpaceRaceTableTests
    {
        // Widths in thousandths of the size, from the space to the tilde, of a font with Arial's widths, which Unity's own skin has.
        private static readonly int[] Regular =
        {
            278, 278, 355, 556, 556, 889, 667, 191, 333, 333, 389, 584, 278, 333, 278, 278, 556, 556, 556, 556, 556, 556, 556, 556, 556, 556, 278, 278, 584, 584, 584, 556,
            1015, 667, 667, 722, 722, 667, 611, 778, 722, 278, 500, 667, 556, 833, 722, 778, 667, 778, 722, 667, 611, 722, 667, 944, 667, 667, 611, 278, 278, 278, 469, 556,
            333, 556, 556, 500, 556, 556, 278, 556, 556, 222, 222, 500, 222, 833, 556, 556, 556, 556, 333, 500, 278, 556, 500, 722, 500, 500, 500, 334, 260, 334, 584,
        };
        private static readonly int[] Bold =
        {
            278, 333, 474, 556, 556, 889, 722, 238, 333, 333, 389, 584, 278, 333, 278, 278, 556, 556, 556, 556, 556, 556, 556, 556, 556, 556, 333, 333, 584, 584, 584, 611,
            975, 722, 722, 722, 722, 667, 611, 778, 722, 278, 556, 722, 611, 833, 722, 778, 667, 778, 722, 667, 611, 722, 667, 944, 667, 667, 611, 333, 278, 333, 584, 556,
            333, 556, 611, 556, 611, 556, 333, 611, 611, 278, 278, 556, 278, 889, 611, 611, 611, 611, 389, 556, 333, 611, 556, 778, 556, 556, 500, 389, 280, 389, 584,
        };

        private static float WidthIn(int[] font, string text, float size)
        {
            return text.Length == 0 ? 0f : 8f + text.Sum(c => c < ' ' || c > '~' ? 1000 : font[c - ' ']) * size / 1000f;
        }

        internal static readonly SpaceRaceFonts Fonts = new SpaceRaceFonts { Cell = t => WidthIn(Regular, t, 13f), Bold = t => WidthIn(Bold, t, 13f), Small = t => WidthIn(Regular, t, 12f) };

        /// <summary>What the two sizes of the window leave for the table, without the frame and the scrollbar.</summary>
        internal const float Wide = 1100f - 20f - 17f, Narrow = 640f - 20f - 17f;

        private static readonly Dictionary<string, string> Shown = new Dictionary<string, string> { { "LiquidFuel", "Liquid Fuel" } };

        internal static List<SpaceRaceRow> Rows(SpaceRaceView view, SpaceRaceTab tab, Dictionary<string, bool> turned, float width = Wide)
        {
            return SpaceRaceTable.Build(view, tab, turned, SpaceRaceColumns.For(width, tab == SpaceRaceTab.Milestones), Fonts, name => Shown.TryGetValue(name, out string shown) ? shown : name);
        }

        /// <summary>As the tab opens.</summary>
        internal static List<SpaceRaceRow> Rows(SpaceRaceView view, SpaceRaceTab tab)
        {
            return Rows(view, tab, new Dictionary<string, bool>());
        }

        private static List<SpaceRaceRow> AllOpen(SpaceRaceView view, SpaceRaceTab tab, float width = Wide)
        {
            return Rows(view, tab, null, width);
        }

        private static SpaceRaceView View(BoardFixture race, string local = Ana)
        {
            RaceManifest rules = race.Race();
            rules.Calendar = RaceCalendar.Write(GameCalendar.StockKerbin);
            return RaceBoardPresentation.Build(race.Board(local), rules, local, _ => true, stats: race.Stats(local));
        }

        /// <summary>Ana, Bogdan and Carol, each with one flight from day 1 to 100 in a ship of that name.</summary>
        private static BoardFixture Race(string anasShip = "Sparrow", string bogdansShip = "Mountaineer")
        {
            var race = new BoardFixture();
            foreach (KeyValuePair<string, string> flight in new Dictionary<string, string> { { Ana, anasShip }, { Bogdan, bogdansShip }, { Carol, "Nautilus" } })
            {
                race.Flew(flight.Key, flight.Key + "1", "t-" + flight.Key, 100, Day(100)).Has(flight.Key, "landings", 0);
                race.Of(flight.Key).VesselNames[flight.Key + "1"] = flight.Value;
                race.Of(flight.Key).ExportedRealTime = new DateTime(2026, 12, 20, 10, 0, 0, DateTimeKind.Utc);
            }
            return race;
        }

        private static BoardFixture Holds(BoardFixture race, string player, string id, double value, double ut, int rule = 1)
        {
            return race.Has(player, id, value, ut, player + "1", rule);
        }

        private static SpaceRaceRow Row(List<SpaceRaceRow> rows, string label)
        {
            return rows.Single(r => r.Label.EndsWith(label, StringComparison.Ordinal));
        }

        private static string[] Labels(IEnumerable<SpaceRaceRow> rows)
        {
            return rows.Select(r => r.Label.Replace("\u25BC ", "v ").Replace("\u25B6 ", "> ")).ToArray();
        }

        private static string[] Texts(SpaceRaceRow row)
        {
            return row.Cells.Select(c => c?.Text).ToArray();
        }

        private static BoardFixture Peaks()
        {
            BoardFixture race = Race();
            Holds(race, Ana, "peak/Kerbin", 2210, Day(40));
            Holds(race, Bogdan, "peak/Kerbin", 4030, Day(60));
            return Holds(race, Carol, "peak/Kerbin", 1160, Day(20));
        }

        // ------------------------------------------------------------------ Records

        /// <summary>Folded, with how many each player holds; the hall of shame is in its own line alone, and the worlds stand below a line.</summary>
        [Fact]
        public void Records_OpenFolded()
        {
            BoardFixture race = Holds(Peaks(), Ana, "fastest-ship", 9000, Day(3));
            Holds(Holds(race, Ana, "longest-drive", 9000, Day(3)), Carol, "biggest-crash", 80, Day(3));
            List<SpaceRaceRow> rows = Rows(View(race), SpaceRaceTab.Records);
            Assert.Equal(new[] { "Records held", "> Speed", "> Distance", "> Ships", "> Explored", "> Supply: most in one flight", "> Landings", "> Instruments", "> Hall of shame",
                "> Kerbin", "> 15 more worlds" }, Labels(rows));
            Assert.Equal(new[] { "2", "1", "0" }, Texts(rows[0]));
            Assert.Equal(new[] { SpaceRaceCellLook.Plain, SpaceRaceCellLook.Plain, SpaceRaceCellLook.Gray }, rows[0].Cells.Select(c => c.Look));
            Assert.Equal(new[] { "1", null, null }, Texts(rows[1]));
            Assert.Equal(new string[3], Texts(Row(rows, "Ships")));
            Assert.Equal(new[] { null, null, "1" }, Texts(Row(rows, "Hall of shame")));
            Assert.Equal(new[] { null, "1", null }, Texts(Row(rows, "Kerbin")));
            Assert.Equal(new[] { "> Kerbin" }, Labels(rows.Where(r => r.HasRule)));
            Assert.All(rows.Skip(1).Where(r => r.Cells != null).SelectMany(r => r.Cells).Where(c => c != null), c => Assert.Equal(SpaceRaceCellLook.Gray, c.Look));
        }

        /// <summary>What was opened stays so, on a later board too; an open heading shows its rows in the place of its counts.</summary>
        [Fact]
        public void WhatWasOpened_StaysOpen()
        {
            var turned = new Dictionary<string, bool> { { "Kerbin", true }, { SpaceRaceTable.MoreWorlds, true }, { "Mun", true } };
            List<SpaceRaceRow> rows = Rows(View(Peaks()), SpaceRaceTab.Records, turned);
            string[] labels = Labels(rows);
            int kerbin = Array.IndexOf(labels, "v Kerbin"), more = Array.IndexOf(labels, "v 15 more worlds");
            Assert.Null(rows[kerbin].Cells);
            Assert.Equal(new[] { "Around by air", "Highest peak", "Lowest point", "Deepest dive", "Around by land or water", "v 15 more worlds", "v Mun", "Highest peak" }, labels.Skip(kerbin + 1).Take(8));
            Assert.Equal("> Minmus", labels.Skip(more + 1).First(l => l.StartsWith("> ", StringComparison.Ordinal)));
            // Once somebody has a number there, the world has a line of its own, and it is still open.
            labels = Labels(Rows(View(Holds(Peaks(), Ana, "peak/Mun", 100, Day(3))), SpaceRaceTab.Records, turned));
            Assert.Equal("v 14 more worlds", labels.Single(l => l.EndsWith("worlds", StringComparison.Ordinal)));
            Assert.True(Array.IndexOf(labels, "v Mun") < Array.IndexOf(labels, "v 14 more worlds"));
        }

        [Fact]
        public void TheHoldersCell_IsFilled_WithShipAndDay()
        {
            SpaceRaceRow row = Row(AllOpen(View(Peaks()), SpaceRaceTab.Records), "Kerbin");
            List<SpaceRaceRow> rows = AllOpen(View(Peaks()), SpaceRaceTab.Records);
            row = rows[rows.FindIndex(r => r.Label.EndsWith("Kerbin", StringComparison.Ordinal)) + 2];
            Assert.Equal("Highest peak", row.Label);
            Assert.Equal(new[] { "2,210 m", "4,030 m", "1,160 m" }, Texts(row));
            Assert.Equal(new[] { "", "Mountaineer, day 60", "" }, row.Cells.Select(c => c.Beside));
            Assert.Equal(new[] { SpaceRaceCellLook.Plain, SpaceRaceCellLook.Filled, SpaceRaceCellLook.Plain }, row.Cells.Select(c => c.Look));
            Assert.Equal("Kerbin, highest peak: Bogdan, 4,030 m, with Mountaineer on day 60. Ana 2,210 m, Carol 1,160 m. "
                + "The highest ground that a ship or a kerbal stood or drove on, in a stay of at least 10 s.", row.Hover);
            Assert.Equal("Kerbin, highest peak. The highest ground that a ship or a kerbal stood or drove on, in a stay of at least 10 s. "
                + "Bogdan, 4,030 m, with Mountaineer on day 60. Ana 2,210 m, Carol 1,160 m.", row.LabelHover);
            Assert.All(row.Cells, c => Assert.Null(c.Hover));
        }

        /// <summary>A long ship's name is cut and the day stays; without room for both the cell has the number alone.</summary>
        [Fact]
        public void AShipWithoutRoom_IsCut_AndInTheNarrowestWindowLeftOut()
        {
            SpaceRaceView view = View(Holds(Race(bogdansShip: "Kerbin Circumnavigator Mark Two"), Bogdan, "fastest-ship", 4030, Day(60)));
            string beside = Row(AllOpen(view, SpaceRaceTab.Records), "Fastest ship").Cells[1].Beside;
            Assert.Matches("^Kerbin C.*[a-z]\\.\\.\\., day 60$", beside);
            SpaceRaceCell narrow = Row(AllOpen(view, SpaceRaceTab.Records, Narrow), "Fastest ship").Cells[1];
            Assert.Equal("", narrow.Beside);
            Assert.Equal("4,030 m/s", narrow.Text);
        }

        [Fact]
        public void ARecordNobodyHas_IsEmpty_AndSaysSoAtTheBottom()
        {
            SpaceRaceRow row = Row(AllOpen(View(Race()), SpaceRaceTab.Records), "Fastest docking");
            Assert.Equal(new string[3], Texts(row));
            Assert.Equal("Fastest docking: Nobody yet. The shortest time from a launch to the first docking in flight with a ship of another launch.", row.Hover);
        }

        [Fact]
        public void TwoInTheSameSecond_ShareIt()
        {
            BoardFixture race = Holds(Holds(Race(), Ana, "fastest-ship", 4030, Day(60)), Bogdan, "fastest-ship", 4030, Day(60) + 0.5);
            SpaceRaceRow row = Row(AllOpen(View(race), SpaceRaceTab.Records), "Fastest ship");
            Assert.Equal(new SpaceRaceCellLook?[] { SpaceRaceCellLook.Shared, SpaceRaceCellLook.Shared, null }, row.Cells.Select(c => c?.Look));
            Assert.StartsWith("Fastest ship: Ana and Bogdan, 4,030 m/s, in the same second of day 60. The highest", row.Hover);
        }

        /// <summary>One made of several flights names none of them.</summary>
        [Fact]
        public void ARecordOfSeveralFlights_NamesNoShip()
        {
            SpaceRaceRow row = Row(AllOpen(View(Holds(Race(), Ana, "most-anomalies", 7, Day(60))), SpaceRaceTab.Records), "Most anomalies");
            Assert.Equal("day 60", row.Cells[0].Beside);
            Assert.StartsWith("Most anomalies: Ana, 7, on day 60. The player who", row.Hover);
        }

        [Fact]
        public void ARecordThatDoesNotCount_IsGray_AndSaysWhy()
        {
            BoardFixture race = Peaks().With(Bogdan, ToolKind.CheatOption, 100);
            List<SpaceRaceRow> rows = AllOpen(View(race), SpaceRaceTab.Records);
            SpaceRaceRow row = rows[rows.FindIndex(r => r.Label == "Around by air") + 1];
            Assert.Equal(new[] { "2,210 m", "does not count, 4,030 m", "1,160 m" }, Texts(row));
            Assert.Equal(new[] { SpaceRaceCellLook.Filled, SpaceRaceCellLook.Gray, SpaceRaceCellLook.Plain }, row.Cells.Select(c => c.Look));
            Assert.StartsWith("Kerbin, highest peak: Ana, 2,210 m, with Sparrow on day 40. Carol 1,160 m. ", row.Hover);
            Assert.Equal("Kerbin, highest peak: Bogdan, 4,030 m, with Mountaineer on day 60. It does not count: flown with a cheat or debug tool.", row.Cells[1].Hover);
            rows = AllOpen(View(race), SpaceRaceTab.Records, Narrow);
            Assert.Equal("does not count", rows[rows.FindIndex(r => r.Label == "Around by air") + 1].Cells[1].Text);
        }

        [Fact]
        public void ANumberByAnOlderRule_IsGray_AndSaysWhy()
        {
            BoardFixture race = Holds(Holds(Race(), Ana, "fastest-ship", 9000, Day(60)), Bogdan, "fastest-ship", 4030, Day(60), 2);
            race.Has(Ana, "dockings", 9).Has(Bogdan, "dockings", 3, rule: 2);
            SpaceRaceRow row = Row(AllOpen(View(race, Bogdan), SpaceRaceTab.Records), "Fastest ship");
            Assert.Equal(new SpaceRaceCellLook?[] { SpaceRaceCellLook.Gray, SpaceRaceCellLook.Filled, null }, row.Cells.Select(c => c?.Look));
            Assert.Equal("Fastest ship: Ana, 9,000 m/s. Ana has another version of Parsek, which counts this in another way.", row.Cells[0].Hover);
            row = Row(AllOpen(View(race, Ana), SpaceRaceTab.Statistics), "Dockings");
            Assert.Equal(new SpaceRaceCellLook?[] { SpaceRaceCellLook.Gray, SpaceRaceCellLook.Plain, null }, row.Cells.Select(c => c?.Text.Length > 0 ? c?.Look : null));
            Assert.Equal("Dockings: Ana, 9. You have another version of Parsek, which counts this in another way.", row.Cells[0].Hover);
            Assert.StartsWith("Dockings: Bogdan 3. How often", row.Hover);
        }

        [Fact]
        public void Cargo_IsCalledWhatTheGameCallsIt()
        {
            BoardFixture race = Holds(Holds(Race(), Ana, "supply/LiquidFuel", 400, Day(50)), Ana, "supply/" + FlightHandover.StoredParts, 4, Day(50));
            List<SpaceRaceRow> rows = AllOpen(View(race), SpaceRaceTab.Records);
            Assert.Equal(new[] { "v Supply: most in one flight", "Liquid Fuel", "Stored parts", "Most stops", "Leanest tanker" },
                Labels(rows.SkipWhile(r => !r.Label.Contains("Supply")).Take(5)));
            Assert.StartsWith("Cargo, Liquid Fuel: Ana, 400, with Sparrow on day 50. ", Row(rows, "Liquid Fuel").Hover);
        }

        // ------------------------------------------------------------------ Statistics

        [Fact]
        public void Statistics_StandOpenInTheirGroups_AndNobodyWins()
        {
            BoardFixture race = Race().Has(Ana, "launches", 41).Has(Bogdan, "launches", 0).Has(Carol, "launches", 1200)
                .Has(Ana, "worlds-visited", 5).Has(Bogdan, "worlds-visited", 0).Has(Ana, "anomalies", 4);
            List<SpaceRaceRow> rows = Rows(View(race), SpaceRaceTab.Statistics);
            Assert.Equal(new[] { "v Flights", "v Explored", "v Fleet", "v Supply" }, Labels(rows.Where(r => r.Kind == SpaceRaceRowKind.Heading)));
            Assert.Equal(new[] { "v Fleet", "Ships in space", "Ships on the ground", "v Supply", "Supply flights flown", "Supply routes set up" }, Labels(rows).SkipWhile(l => l != "v Fleet"));
            SpaceRaceRow launches = Row(rows, "Launches");
            Assert.Equal(new[] { "41", "0", "1,200" }, Texts(launches));
            Assert.Equal(new[] { SpaceRaceCellLook.Plain, SpaceRaceCellLook.Gray, SpaceRaceCellLook.Plain }, launches.Cells.Select(c => c.Look));
            Assert.StartsWith("Launches: Carol 1,200, Ana 41. How many ships", launches.Hover);
            Assert.Equal(new[] { "5 of 16", "0", "" }, Texts(Row(rows, "Worlds visited")));
            Assert.Equal("4 of 42", Row(rows, "Anomalies discovered").Cells[0].Text);
            Assert.DoesNotContain(rows.Where(r => r.Cells != null).SelectMany(r => r.Cells), c => c != null && c.Look > SpaceRaceCellLook.Gray);
        }

        [Fact]
        public void WithoutNumbers_TheCellsAreEmpty_AndSayWhy()
        {
            BoardFixture race = new BoardFixture().Flew(Ana, "a", "t", 100, 200).Flew(Bogdan, "b", "t2", 100, 200);
            race.Of(Bogdan).ExportedRealTime = new DateTime(2026, 12, 20, 10, 0, 0, DateTimeKind.Utc);
            SpaceRaceView view = View(race);
            view.Players[1].SharedAt = null;
            SpaceRaceRow row = Row(AllOpen(view, SpaceRaceTab.Statistics), "Dockings");
            Assert.Equal(new[] { "", "" }, Texts(row));
            Assert.Equal("Dockings: Your flights are still being counted.", row.Cells[0].Hover);
            Assert.Equal("Dockings: Bogdan has not synced anything yet.", row.Cells[1].Hover);
            view.Players[1].SharedAt = DateTime.UtcNow;
            row = Row(AllOpen(view, SpaceRaceTab.Records), "Fastest ship");
            Assert.Equal("Fastest ship: Bogdan has another version of Parsek, which does not count this.", row.Cells[1].Hover);
            Assert.StartsWith("Fastest ship: Your flights are still being counted. ", row.Hover);
            Assert.Equal(new string[2], Texts(Rows(view, SpaceRaceTab.Records)[0]));
        }

        /// <summary>What hangs on the others' flights is counted after the rest: until then it is no matter of another version.</summary>
        [Fact]
        public void TheirFlagsVisited_OfAPlayerWhoHasSyncedTheRest_IsOnlyNotThereYet()
        {
            SpaceRaceView view = View(Race());
            StatLine line = view.Stats.Lines.First(l => l.Entry.ChangesWithRivals);
            SpaceRaceRow row = AllOpen(view, SpaceRaceTab.Statistics).First(r => r.Cells != null && r.Cells[1]?.Hover?.Contains("has not synced this number yet.") == true);
            Assert.True(line.Entry.IsTotal);
            Assert.EndsWith(": Bogdan has not synced this number yet.", row.Cells[1].Hover);
            Assert.EndsWith(": Your flights are still being counted.", row.Cells[0].Hover);
            Assert.EndsWith("has another version of Parsek, which does not count this.", Row(AllOpen(view, SpaceRaceTab.Statistics), "Dockings").Cells[1].Hover);
        }

        // ------------------------------------------------------------------ Milestones

        /// <summary>Those without points stand with their world, one of no world with the home world's, and say that they bring none.</summary>
        [Fact]
        public void MilestonesWithoutPoints_StandWithTheOthers()
        {
            BoardFixture race = Race().Reached(Ana, "ReachedSpace", Day(1)).Reached(Ana, "Mun/Landing", Day(5));
            Holds(Holds(race, Carol, "splashdown/Kerbin", 8045, 8045), Bogdan, "splashdown/Kerbin", 15160, 15160);
            Holds(Holds(race, Ana, "splashdown/Kerbin", Day(2), Day(2)), Ana, "supply-flight", Day(9), Day(9));
            List<SpaceRaceRow> rows = Rows(View(race), SpaceRaceTab.Milestones);
            string[] labels = Labels(rows);
            Assert.Equal(new[] { "v Kerbin", "v Mun" }, labels.Where(l => l.StartsWith("v ", StringComparison.Ordinal)));
            Assert.Equal(new[] { "First splashdown", "First supply flight", "Into orbit in one piece", "Into orbit by jetpack", "v Mun" }, labels.Skip(Array.IndexOf(labels, "v Mun") - 4).Take(5));
            Assert.Matches("^> [0-9]+ more worlds$", labels.Last());
            SpaceRaceRow row = Row(rows, "First splashdown");
            Assert.Equal(SpaceRaceRowKind.Entry, row.Kind);
            Assert.Equal(new[] { "day 2", "day 1, 4:12:40", "day 1, 2:14:05" }, Texts(row));
            Assert.Equal(new[] { SpaceRaceCellLook.Plain, SpaceRaceCellLook.Plain, SpaceRaceCellLook.Filled }, row.Cells.Select(c => c.Look));
            Assert.All(row.Cells, c => Assert.Equal("", c.Beside));
            Assert.StartsWith("Kerbin, first splashdown: Carol, day 1, 2:14:05, with Nautilus. Bogdan day 1, 4:12:40, Ana day 2, 1:00:00. It brings no points.", row.Hover);
            Assert.All(rows.Where(r => r.Kind == SpaceRaceRowKind.Heading), r => Assert.Null(r.Cells));
        }

        /// <summary>The same worlds stand apart on both tabs, whichever of them has the number.</summary>
        [Fact]
        public void AWorldSomebodyReached_HasALineOfItsOwn_OnBothTabs()
        {
            SpaceRaceView view = View(Holds(Race().Reached(Ana, "Duna/Flyby", Day(50)), Carol, "peak/Mun", 100, Day(3)));
            Assert.Equal(new[] { "> Kerbin", "> Mun", "> Duna", "> 13 more worlds" }, Labels(Rows(view, SpaceRaceTab.Records)).SkipWhile(l => l != "> Kerbin"));
            Assert.Equal(new[] { "v Kerbin", "v Mun", "v Duna" }, Labels(Rows(view, SpaceRaceTab.Milestones)).Where(l => l.StartsWith("v ", StringComparison.Ordinal)));
        }

        // ------------------------------------------------------------------ the sentences, and what has room

        [Fact]
        public void EveryTab_SaysWhatItShows()
        {
            Assert.Equal("The day each player first did it. The filled cell was the earliest.", SpaceRaceText.TabSays(SpaceRaceTab.Milestones));
            Assert.Equal("How many times each player did it. Only what was flown by hand counts, never what a route or loop repeats.", SpaceRaceText.TabSays(SpaceRaceTab.Statistics));
            Assert.Equal("The best single one of each player. The filled cell holds the record. Only what was flown by hand counts.", SpaceRaceText.TabSays(SpaceRaceTab.Records));
            Assert.Equal("The best single one of each player. The filled cell holds the record.", SpaceRaceText.TabSays(SpaceRaceTab.Records, t => Fonts.Cell(t) <= Narrow));
            foreach (SpaceRaceTab tab in Enum.GetValues(typeof(SpaceRaceTab)))
            {
                Assert.True(Fonts.Cell(SpaceRaceText.TabSays(tab)) <= Wide, tab.ToString());
                Assert.True(Fonts.Cell(SpaceRaceText.TabSays(tab, t => Fonts.Cell(t) <= Narrow - 95f)) <= Narrow, tab.ToString());
            }
        }

        /// <summary>Every entry with a long number and a long ship, in both sizes of the window: no text is wider than its place.</summary>
        [Theory]
        [InlineData(Wide)]
        [InlineData(Narrow)]
        public void EveryTextHasRoom(float width)
        {
            SpaceRaceView view = View(Full());
            foreach (SpaceRaceTab tab in new[] { SpaceRaceTab.Milestones, SpaceRaceTab.Statistics, SpaceRaceTab.Records })
            {
                SpaceRaceColumns columns = SpaceRaceColumns.For(width, tab == SpaceRaceTab.Milestones);
                List<SpaceRaceRow> rows = AllOpen(view, tab, width);
                Assert.True(rows.Count > 20);
                foreach (SpaceRaceRow row in rows)
                {
                    bool isHeading = row.Kind == SpaceRaceRowKind.Heading || row.Kind == SpaceRaceRowKind.Held;
                    Assert.True((isHeading ? Fonts.Bold(row.Label) : Fonts.Cell(row.Label) + SpaceRaceWindowUI.StepIndent) <= columns.NameWidth, row.Label);
                    Assert.True(width == Narrow || !row.Label.EndsWith("...", StringComparison.Ordinal), row.Label + " is cut in the wide window");
                    foreach (SpaceRaceCell cell in (row.Cells ?? new SpaceRaceCell[0]).Where(c => c != null))
                    {
                        float number = cell.Look == SpaceRaceCellLook.Filled ? Fonts.Bold(cell.Text) : Fonts.Cell(cell.Text);
                        Assert.True(number + Fonts.Small(cell.Beside) <= columns.PlayerWidth + 0.01f, row.Label + ": " + cell.Beside + " | " + cell.Text);
                        Assert.DoesNotContain("...", cell.Text);
                    }
                }
            }
        }

        /// <summary>The bottom line holds every hover, says nothing twice, and begins with what it is about.</summary>
        [Fact]
        public void EveryHover_FitsTheBottomLine()
        {
            BoardFixture race = Full();
            race.Of(Carol).Recordings.Last().Tools.Add(new StandingMark { MarkKind = nameof(ToolKind.CheatTeleport), UT = 100 });
            int seen = 0;
            foreach (SpaceRaceView view in new[] { View(race), View(new BoardFixture().Flew(Ana, "a", "t", 100, 200).Flew(Bogdan, "b", "t", 100, 200)) })
                foreach (SpaceRaceTab tab in new[] { SpaceRaceTab.Milestones, SpaceRaceTab.Statistics, SpaceRaceTab.Records })
                    foreach (SpaceRaceRow row in AllOpen(view, tab))
                        foreach (string hover in new[] { row.Hover, row.LabelHover }.Concat((row.Cells ?? new SpaceRaceCell[0]).Where(c => c?.Hover != null).Select(c => c.Hover)).Where(h => h.Length > 0))
                        {
                            Assert.InRange(hover.Length, 1, SpaceRaceText.HoverMost);
                            string[] sentences = hover.Split(new[] { ". " }, StringSplitOptions.None).Select(s => s.TrimEnd('.')).ToArray();
                            Assert.True(sentences.Distinct().Count() == sentences.Length, hover);
                            Assert.DoesNotMatch("[^ -~]", hover);
                            seen++;
                        }
            Assert.True(seen > 600, seen.ToString());
        }

        /// <summary>A number of every entry for all four, each the longest of its unit.</summary>
        private static BoardFixture Full()
        {
            var race = new BoardFixture();
            foreach (string player in new[] { Ana, Bogdan, Carol, Dan })
            {
                race.Flew(player, player + "1", "t-" + player, 100, Day(9000));
                race.Of(player).VesselNames[player + "1"] = string.Concat(Enumerable.Repeat("Wandering Mammoth ", 5)) + player;
                race.Of(player).Look = new StandingLook { DisplayName = "WWWWWWW" + char.ToUpperInvariant(player[0]), SiteSlot = 1 };
                double later = player[0] - 'a';
                foreach (StatEntry entry in StatTable.Entries)
                    foreach (string name in entry.ForWorld != null ? StatWorld.AllOf(race.Race()).Where(entry.ForWorld).Select(w => w.Name)
                        : entry.Names != null ? new[] { "LiquidFuel", FlightHandover.StoredParts } : new string[] { null })
                    {
                        double ut = Day(8888) + later;
                        race.Has(player, entry.RowId(name), entry.Unit == StatUnit.Date ? ut : entry.OutOf != null ? 42 : LongestOf(entry.Unit) - later * 1e-3, entry.IsTotal ? double.NaN : ut,
                            entry.IsTotal ? null : player + "1", entry.RuleNumber);
                    }
            }
            return race;
        }

        private static double LongestOf(StatUnit unit)
        {
            switch (unit)
            {
                case StatUnit.Count: return 1234567;
                case StatUnit.Duration: return 21600 * 9 + 3600 * 5;
                case StatUnit.Distance: return 999990;
                case StatUnit.Funds: return 123456789;
                case StatUnit.Percent: return 100;
                case StatUnit.Mass: return 12345.6;
                default: return 12345.67;
            }
        }

        // ------------------------------------------------------------------ the gallery

        /// <summary>The pictures have what they are there for: every look of a cell, and free places.</summary>
        [Fact]
        public void ThePictures_ShowEveryLook()
        {
            var looks = new HashSet<string>();
            foreach (GuiMockState state in GuiMockCatalogue.ForWindow(GuiMockSession.SpaceRaceWindow).Where(s => s.Tab == "statistics" || s.Tab == "records"))
            {
                GuiMockSpaceRace mock = state.Build().SpaceRace;
                List<SpaceRaceRow> rows = Rows(mock.View, state.Tab == "records" ? SpaceRaceTab.Records : SpaceRaceTab.Statistics, mock.IsAllOpen ? null : new Dictionary<string, bool>());
                foreach (SpaceRaceCell cell in rows.Where(r => r.Kind == SpaceRaceRowKind.Entry).SelectMany(r => r.Cells))
                    looks.Add(state.Tab + " " + (cell == null ? "nothing" : cell.Text.Length == 0 ? "not counted" : cell.Text.StartsWith(SpaceRaceText.DoesNotCount, StringComparison.Ordinal) ? "does not count"
                        : cell.Hover != null ? "older rule" : cell.Look.ToString()));
            }
            Assert.Equal(new[] { "records Filled", "records Plain", "records does not count", "records not counted", "records nothing", "records older rule",
                "statistics Gray", "statistics Plain", "statistics not counted", "statistics older rule" }, looks.OrderBy(l => l, StringComparer.Ordinal));
        }
    }
}
