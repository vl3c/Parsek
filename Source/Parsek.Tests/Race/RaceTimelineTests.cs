using System.Collections.Generic;
using System.Linq;
using Xunit;
using static Parsek.Tests.Race.BoardFixture;

namespace Parsek.Tests.Race
{
    /// <summary>The Timeline tab of the Space Race window (multiplayer R7-06, R7-07; design 7.13).</summary>
    public class RaceTimelineTests
    {
        private static readonly long[] NoneTurned = new long[0];

        private sealed class Flown
        {
            internal readonly BoardFixture Race = new BoardFixture();
            private int flights;

            internal Flown(params string[] players)
            {
                foreach (string player in players)
                    Race.Of(player);
            }

            internal Flown At(string player, int day)
            {
                Race.Of(player).FrontierUT = Day(day);
                return this;
            }

            /// <summary>A flight launched on a day, and what it reached: <c>8 Mun/Orbit</c>.</summary>
            internal Flown Launch(string player, string ship, int day, params string[] reached)
            {
                string id = "f" + ++flights;
                Race.Flew(player, id, "t" + id, Day(day), Day(day + 400));
                Race.Of(player).Recordings.Last().LaunchSite = "Launch Pad";
                if (ship != null)
                    Race.Of(player).VesselNames[id] = ship;
                foreach (string one in reached)
                    Race.Claims(player, one.Substring(one.IndexOf(' ') + 1), Day(int.Parse(one.Substring(0, one.IndexOf(' ')))) + 60, id);
                return this;
            }

            internal SpaceRaceView View()
            {
                return RaceRankingTests.View(Race);
            }

            internal RaceTimeline Build(int today, bool launches = true, long[] turned = null, int foldAbove = RaceTimeline.FoldAbove)
            {
                return RaceTimeline.Build(View(), Day(today), launches, turned ?? NoneTurned, foldAbove);
            }
        }

        private static string Item(TimelineItem item)
        {
            return item.Date != null ? SpaceRaceText.ShortMilestone(item.Date.Row.LadderRow.Id) + " " + item.Date.PlaceTaken
                : (SpaceRaceText.ShipLine(item) + " " + SpaceRaceText.LaunchWord(item)).Trim();
        }

        private static string Row(RaceTimeline timeline, TimelineRow row)
        {
            switch (row.RowKind)
            {
                case TimelineRowKind.You: return "You " + row.Day;
                case TimelineRowKind.FlownTo: return "End " + row.Day + ": " + string.Join(",", row.Cells.Select(c => c.EndsHere ? "x" : ""));
                case TimelineRowKind.Span: return (row.IsOpen ? "- " : "+ ") + SpaceRaceText.Span(row.Day) + ": "
                    + string.Join(" | ", row.Cells.Select(c => (SpaceRaceText.LaunchCount(c.Launches) + " " + c.Points.ToShort()).Trim()));
                default: return row.Day + ": " + string.Join(" | ", row.Cells.Select(c => string.Join(", ", c.Items.Select(Item))));
            }
        }

        private static string[] Rows(RaceTimeline timeline)
        {
            return timeline.Rows.Select(r => Row(timeline, r)).ToArray();
        }

        [Fact]
        public void OneRowForEachDayWithAnythingInIt_AndTheOwnDayAmongThem()
        {
            // Bogdan has more points and stands first.
            var race = new Flown(Ana, Bogdan).At(Ana, 6).At(Bogdan, 9)
                .Launch(Ana, "Sparrow", 3, "3 Kerbin/Orbit", "5 Kerbin/ReturnFromOrbit")
                .Launch(Bogdan, "Flea", 2, "8 Mun/Orbit", "8 Mun/Landing");
            Assert.Equal(new[]
            {
                "2: Flea launch | ",
                "3:  | Sparrow launch, Kerbin orbit 1",
                "5:  | Home from orbit 1",
                "You 6",
                "8: Mun orbit 1, Mun landing 1 | ",
                "End 9: x,",
            }, Rows(race.Build(6)));
        }

        [Fact]
        public void WithoutTheLaunches_OnlyTheMilestonesStay()
        {
            var race = new Flown(Ana).At(Ana, 6).Launch(Ana, "Sparrow", 3, "4 Kerbin/Orbit").Launch(Ana, "Wren", 5);
            Assert.Equal(new[] { "3: Sparrow launch", "4: Kerbin orbit 1", "5: Wren launch", "You 6" }, Rows(race.Build(6)));
            Assert.Equal(new[] { "4: Kerbin orbit 1", "You 6" }, Rows(race.Build(6, launches: false)));
        }

        [Fact]
        public void AShipIsNamedAgain_WhenAnotherCameBetween()
        {
            var race = new Flown(Ana).At(Ana, 9).Launch(Ana, "Sparrow", 1, "2 Kerbin/Orbit", "6 Mun/Orbit").Launch(Ana, "Wren", 4, "5 Mun/Flyby");
            Assert.Equal(new[] { "1: Sparrow launch", "2: Kerbin orbit 1", "4: Wren launch", "5: Mun fly-by 1", "6: Sparrow, Mun orbit 1", "You 9" },
                Rows(race.Build(9)));
        }

        [Fact]
        public void LaunchesThatBroughtNothing_AreGathered_UpToTheNextMilestoneAndTheOwnDay()
        {
            var race = new Flown(Ana, Bogdan).At(Ana, 6).At(Bogdan, 20)
                .Launch(Bogdan, "Hop 1", 2).Launch(Bogdan, "Hop 2", 3).Launch(Bogdan, "Hop 3", 5).Launch(Bogdan, null, 8).Launch(Bogdan, "Hop 5", 9)
                .Launch(Bogdan, "Goer", 10, "10 Kerbin/Orbit").Launch(Bogdan, "Hop 6", 12);
            RaceTimeline timeline = race.Build(6);
            Assert.Equal(new[] { "2: Hop 1 +2 3 launches | ", "You 6", "8: a ship +1 2 launches | ", "10: Goer launch, Kerbin orbit 1 | ", "12: Hop 6 launch | ", "End 20: x," },
                Rows(timeline));
            Assert.Equal("Bogdan launched Hop 1 (day 2), Hop 2 (day 3), Hop 3 (day 5). None of them reached a milestone.",
                SpaceRaceText.LaunchHover(race.View(), timeline.Rows[0].Cells[0].Items[0], timeline.Columns[0].Player));
            Assert.Equal("Bogdan launched Goer on day 10, 1:00:00, from Launch Pad.",
                SpaceRaceText.LaunchHover(race.View(), timeline.Rows[3].Cells[0].Items[0], timeline.Columns[0].Player));
        }

        [Fact]
        public void ManyGatheredLaunches_FitTheHover()
        {
            var race = new Flown(Ana).At(Ana, 90);
            for (int i = 1; i <= 40; i++)
                race.Launch(Ana, "A rather long name " + i, i);
            RaceTimeline timeline = race.Build(90);
            TimelineItem item = Assert.Single(timeline.Rows[0].Cells[0].Items);
            string hover = SpaceRaceText.LaunchHover(race.View(), item, 0);
            Assert.InRange(hover.Length, 150, SpaceRaceText.HoverMost);
            Assert.Matches(@" and \d+ more\. None of them reached a milestone\.$", hover);
        }

        [Fact]
        public void ARowSaysHowFarEachPlayerHadCome()
        {
            var race = new Flown(Ana, Bogdan).At(Ana, 9).At(Bogdan, 4).Launch(Bogdan, "Flea", 2, "3 Mun/Orbit").Launch(Ana, "Wren", 7, "7 Kerbin/Orbit");
            RaceTimeline timeline = race.Build(9);
            Assert.Equal(new[] { "2: Flea launch | ", "3: Mun orbit 1 | ", "End 4: x,", "7:  | Wren launch, Kerbin orbit 1", "You 9" }, Rows(timeline));
            Assert.Equal(new[] { "True True", "True True", "True True", "False True" },
                timeline.Rows.Where(r => r.Cells != null).Select(r => string.Join(" ", r.Cells.Select(c => c.IsFlown))));
            Assert.Equal(new[] { true, false, true, false }, timeline.Rows.Where(r => r.Cells != null).Select(r => r.IsStriped));
        }

        [Fact]
        public void APlayerWhoSharedNoFlight_HasNoLastDay()
        {
            var race = new Flown(Ana, Bogdan).At(Ana, 3).Launch(Ana, "Sparrow", 1);
            RaceTimeline timeline = race.Build(3);
            Assert.Equal(new[] { "1: Sparrow launch | ", "You 3" }, Rows(timeline));
            Assert.False(timeline.Rows[0].Cells[1].IsFlown);
            RacePlayerBlock bogdan = race.View().Players[timeline.Columns[1].Player];
            bogdan.SharedAt = new System.DateTime(2026, 12, 26);
            Assert.Equal("nothing flown yet", SpaceRaceText.FlownTo(bogdan, 3));
            bogdan.SharedAt = null;
            Assert.Equal("", SpaceRaceText.FlownTo(bogdan, 3));
        }

        [Fact]
        public void ARowIsAsHighAsItsFullestColumn()
        {
            var race = new Flown(Ana, Bogdan).At(Ana, 9).Launch(Ana, "Wren", 3, "3 Mun/Orbit", "3 Mun/Landing").Launch(Bogdan, "Flea", 3);
            Assert.Equal(3, race.Build(9).Rows[0].Lines);
        }

        // --- the line of the own day ---

        [Fact]
        public void TheOwnDaySaysWhoseFlightsAreBelowIt()
        {
            Assert.Equal("You are on day 1. Nothing flown yet.", SpaceRaceText.YourDay(new Flown(Ana).Build(1)));
            var race = new Flown(Ana, Bogdan).At(Ana, 6).At(Bogdan, 9).Launch(Ana, "Sparrow", 3, "5 Kerbin/Orbit");
            Assert.Equal("You are on day 6.", SpaceRaceText.YourDay(race.Build(6)));
            Assert.Equal("You are on day 4. You have already flown what is below.", SpaceRaceText.YourDay(race.Build(4)));
            race.Launch(Bogdan, "Flea", 8);
            Assert.Equal("You are on day 6. The others have already flown what is below.", SpaceRaceText.YourDay(race.Build(6)));
            Assert.Equal("You are on day 4. What is below has already been flown.", SpaceRaceText.YourDay(race.Build(4)));
            // Hidden launches are not below.
            Assert.Equal("You are on day 6.", SpaceRaceText.YourDay(race.Build(6, launches: false)));
            // Launches that are not shown were flown all the same.
            Assert.Equal("You are on day 6.", SpaceRaceText.YourDay(new Flown(Ana).Launch(Ana, "Flea", 2).Build(6, launches: false)));
        }

        [Fact]
        public void OnADayWithSomethingInIt_TheLineStandsBelowIt()
        {
            Assert.Equal(new[] { "3: Sparrow launch", "You 3" }, Rows(new Flown(Ana).At(Ana, 3).Launch(Ana, "Sparrow", 3).Build(3)));
        }

        // --- the folded days ---

        private static Flown ALongGame()
        {
            return new Flown(Ana, Bogdan).At(Ana, 150).At(Bogdan, 305)
                .Launch(Ana, "Sparrow", 3, "3 Kerbin/Orbit").Launch(Ana, "Wren", 100).Launch(Ana, "Wren 2", 101).Launch(Ana, "Wren 3", 120, "120 Mun/Flyby")
                .Launch(Bogdan, "Flea", 201, "204 Mun/Landing", "204 Mun/Orbit").Launch(Bogdan, "Flea 2", 300);
        }

        [Fact]
        public void ALongTimelineIsFoldedByHundreds_AndTheOwnHundredIsOpen()
        {
            Assert.DoesNotContain(ALongGame().Build(150).Rows, r => r.RowKind == TimelineRowKind.Span);
            Assert.Equal(new[]
            {
                "+ 1-100: 0 | 2 launches 24",
                "- 101-200: 0 | 2 launches 26",
                "101:  | Wren 2 launch",
                "120:  | Wren 3 launch, Mun fly-by 1",
                "You 150",
                "+ 201-300: 2 launches 56 | 0",
                "+ 301-400: 0 | 0",
            }, Rows(ALongGame().Build(150, foldAbove: 3)));
        }

        [Fact]
        public void AClickedHundredTurns_AndTheOwnDayIsSaidAlsoWhereItIsShut()
        {
            Assert.Equal(new[]
            {
                "+ 1-100: 0 | 2 launches 24",
                "+ 101-200: 0 | 2 launches 26",
                "You 150",
                "- 201-300: 2 launches 56 | 0",
                "201: Flea launch | ",
                "204: Mun orbit 1, Mun landing 1 | ",
                "300: Flea 2 launch | ",
                "+ 301-400: 0 | 0",
            }, Rows(ALongGame().Build(150, turned: new long[] { 101, 201 }, foldAbove: 3)));
        }

        [Theory]
        [InlineData(1, 1)]
        [InlineData(100, 1)]
        [InlineData(101, 101)]
        [InlineData(811, 801)]
        public void AHundredBeginsAtItsFirstDay(long day, long span)
        {
            Assert.Equal(span, RaceTimeline.SpanOf(day));
        }

        // --- where the tab opens ---

        [Fact]
        public void TheTabOpensOnTheOwnDay_WithAWholeRowAtTheTop()
        {
            // Twenty rows of 20 px in a view of 100.
            float[] tops = Enumerable.Range(0, 21).Select(i => i * 20f).ToArray();
            float at = SpaceRaceWindowUI.ScrollToYourDay(tops, 10, 100f);
            Assert.Contains(at, tops);
            Assert.InRange(tops[10] - at, 0f, 62f);
            Assert.Equal(0f, SpaceRaceWindowUI.ScrollToYourDay(tops, 0, 100f));
            Assert.Equal(300f, SpaceRaceWindowUI.ScrollToYourDay(tops, 19, 100f));
            Assert.Equal(0f, SpaceRaceWindowUI.ScrollToYourDay(new[] { 0f, 20f, 40f }, 1, 100f));
        }
    }
}
