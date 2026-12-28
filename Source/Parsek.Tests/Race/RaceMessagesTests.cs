using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using Xunit;
using static Parsek.Tests.Race.BoardFixture;

namespace Parsek.Tests.Race
{
    /// <summary>The words when a first changes hands (multiplayer R4-07, rows M1 to M12 of its plan) and when a player reaches one (R7-10).</summary>
    public class RaceMessagesTests : IDisposable
    {
        private const string Landing = "Mun/Landing";
        private readonly CultureInfo culture = Thread.CurrentThread.CurrentCulture;

        public RaceMessagesTests()
        {
            Thread.CurrentThread.CurrentCulture = new CultureInfo("de-DE");
        }

        public void Dispose()
        {
            Thread.CurrentThread.CurrentCulture = culture;
        }

        /// <summary>One world: <c>ana 42, bogdan 30.5</c>, the days of the Mun landing. The players are always all there.</summary>
        private static RaceBoard World(string dates, string milestone = Landing)
        {
            var world = new BoardFixture();
            string[] players = { Ana, Bogdan, Carol };
            for (int look = 0; look < players.Length; look++)
                world.Of(players[look]).Look.Look = look;
            Add(world, dates, milestone);
            return world.Board();
        }

        private static void Add(BoardFixture world, string dates, string milestone)
        {
            foreach (string date in dates.Split(new[] { ", " }, StringSplitOptions.RemoveEmptyEntries))
            {
                string[] parts = date.Split(' ');
                world.Reached(parts[0], milestone, Day(1) + (double.Parse(parts[1], CultureInfo.InvariantCulture) - 1) * 21600);
            }
        }

        private static RaceNews Since(RaceTold told, RaceBoard board, bool away = false)
        {
            return RaceMessages.Since(told, board, Ana, GameCalendar.StockKerbin, away);
        }

        private static string[] Texts(RaceNews news)
        {
            return news.Messages.Select(m => m.Text).ToArray();
        }

        private static RaceTold Told(RaceBoard board)
        {
            // As the next game reads it.
            return RaceTold.Read(Since(null, board).Told.Write());
        }

        private static string Said(string before, string after)
        {
            RaceBoard board = World(after);
            RaceNews news = Since(Told(World(before)), board);
            // Once, and never again.
            Assert.Empty(Since(news.Told, board).Messages);
            Assert.Same(news.Told, Since(news.Told, board).Told);
            return string.Join("; ", Texts(news));
        }

        [Theory]
        [InlineData("ana 42", "ana 42, bogdan 30", "Bogdan took Mun landing: day 30 beats your day 42")] // M1, M11
        [InlineData("ana 42, bogdan 30", "ana 42", "Mun landing is yours now: day 42")] // M2
        [InlineData("ana 42", "ana 42, bogdan 42", "Bogdan matched your day 42 on Mun landing: you share its points")] // M3
        [InlineData("bogdan 40", "bogdan 40, ana 31", "Mun landing is yours: day 31 beats Bogdan's day 40")] // M4
        [InlineData("bogdan 40", "bogdan 40, carol 31", "Carol: Mun landing, day 31 (1st)")] // M5
        [InlineData("", "ana 42", "")] // M8
        [InlineData("ana 42, bogdan 30", "ana 42, bogdan 29", "")] // M9
        [InlineData("ana 42, bogdan 42", "ana 42", "Bogdan no longer shares Mun landing with you")]
        [InlineData("ana 42, bogdan 42", "ana 42, bogdan 30", "Bogdan took Mun landing: day 30 beats your day 42")]
        [InlineData("ana 42, bogdan 42", "ana 31, bogdan 42", "Mun landing is yours: day 31 beats Bogdan's day 42")]
        [InlineData("ana 42", "ana 30, bogdan 30", "You share Mun landing with Bogdan: day 30")]
        [InlineData("bogdan 30", "ana 30, bogdan 30", "You share Mun landing with Bogdan: day 30")]
        [InlineData("ana 42", "ana 42, bogdan 30, carol 30", "Bogdan and Carol took Mun landing: day 30 beat your day 42")]
        [InlineData("ana 42, bogdan 42", "ana 42, bogdan 42, carol 42", "Carol matched your day 42 on Mun landing: you share its points")]
        // The player's own date is gone (a rewind of the flight): nothing of theirs was beaten.
        [InlineData("ana 42, bogdan 50", "bogdan 50", "Bogdan now holds Mun landing: day 50")]
        [InlineData("ana 42, bogdan 42", "", "")]
        // Nobody else's business: a better date of a first that was this player's alone.
        [InlineData("ana 42", "ana 31", "")]
        [InlineData("ana 42, bogdan 50", "ana 42, bogdan 45", "")]
        [InlineData("bogdan 40, carol 50", "bogdan 40, carol 31", "")]
        // The first date of another player (R7-10), whoever is 1st.
        [InlineData("", "bogdan 31", "Bogdan: Mun landing, day 31 (1st)")]
        [InlineData("ana 30", "ana 30, bogdan 31", "Bogdan: Mun landing, day 31 (2nd)")]
        [InlineData("ana 30, bogdan 31", "ana 30, bogdan 31, carol 45", "Carol: Mun landing, day 45 (3rd)")]
        [InlineData("ana 30", "ana 30, bogdan 31, carol 45", "Bogdan: Mun landing, day 31 (2nd); Carol: Mun landing, day 45 (3rd)")]
        [InlineData("carol 45", "bogdan 45, carol 45", "Bogdan: Mun landing, day 45 (1st)")]
        // One date that is somebody's first and takes the row is told once; the other player's own is told beside it.
        [InlineData("ana 42", "ana 42, bogdan 30, carol 50", "Bogdan took Mun landing: day 30 beats your day 42; Carol: Mun landing, day 50 (3rd)")]
        [InlineData("bogdan 40", "ana 31, bogdan 40, carol 50", "Mun landing is yours: day 31 beats Bogdan's day 40; Carol: Mun landing, day 50 (3rd)")]
        public void AFirstThatChangesHands(string before, string after, string said)
        {
            Assert.Equal(said, Said(before, after));
        }

        /// <summary>A date "no retakes" keeps from the first can be the earlier one: it beats nothing and is not beaten.</summary>
        [Theory]
        [InlineData(Ana, Bogdan, "Bogdan now holds Mun landing: day 40")]
        [InlineData(Bogdan, Ana, "Mun landing is yours now: day 40")]
        public void ADateThatCameTooLateForTheFirst_IsNotCompared(string late, string other, string said)
        {
            var world = new BoardFixture { NoRetakes = true };
            world.ReachedSince(late, Landing, 29 * 21600, 1).Of(other);
            RaceTold told = Told(world.Board());
            world = new BoardFixture { NoRetakes = true };
            world.ReachedSince(other, Landing, 39 * 21600, 2).ReachedSince(late, Landing, 19 * 21600, 5).Saw(late, 5, other, 2);
            Assert.Equal(new[] { said }, Texts(Since(told, world.Board())));
        }

        // M10. The day is the same, so the time of day says who was first.
        [Fact]
        public void TwoDatesOfOneDay_HaveTheirTime()
        {
            var before = new BoardFixture().Reached(Ana, Landing, 41 * 21600 + 7200);
            before.Of(Bogdan);
            RaceTold told = Told(before.Board());
            before.Reached(Bogdan, Landing, 41 * 21600 + 3605.9);
            Assert.Equal(new[] { "Bogdan took Mun landing: day 42, 1:00:05 beats your day 42, 2:00:00" }, Texts(Since(told, before.Board())));
        }

        // M6. A newcomer, or a save whose files were rebuilt.
        [Fact]
        public void WithNothingToldYet_NothingIsSaid()
        {
            RaceNews news = Since(null, World("ana 42, bogdan 30"), away: true);
            Assert.Empty(news.Messages);
            Assert.Empty(news.Changes);
            Assert.Empty(news.Reached);
            Assert.Equal(new[] { Bogdan }, news.Told.Of(Landing).Holders);
        }

        // M7, M12.
        [Theory]
        [InlineData(2, false, null)]
        [InlineData(3, false, "Bogdan: 3 milestones, all taken from you")]
        [InlineData(5, true, "Bogdan: 5 milestones while you were away, all taken from you")]
        public void MoreThanTwo_BecomeOneMessage_ForEachPlayer(int changed, bool away, string said)
        {
            string[] firsts = { "Mun/Orbit", Landing, "Mun/ReturnFromSurface", "Minmus/Orbit", "Minmus/Landing" };
            var world = new BoardFixture();
            world.Of(Bogdan).Look.Look = 1;
            foreach (string first in firsts)
                Add(world, "ana 42", first);
            RaceTold told = Told(world.Board());
            foreach (string first in firsts.Take(changed))
                Add(world, "bogdan 30", first);
            RaceNews news = Since(told, world.Board(), away);
            Assert.Equal(changed, news.Changes.Count);
            if (said != null)
                Assert.Equal(new[] { said }, Texts(news));
            else
                Assert.Equal(changed, news.Messages.Count);
            Assert.All(news.Messages, m => Assert.Equal(1, m.Look));
        }

        /// <summary>Of three things from three sides each keeps its own words; of more, a player's become a number.</summary>
        [Theory]
        [InlineData("bogdan Mun/Orbit 30, carol Mun/Landing 50, bogdan Mun/Flyby 50", false,
            "Bogdan: 2 milestones, 1 taken from you; Carol: Mun landing, day 50 (2nd)")]
        [InlineData("bogdan Mun/Orbit 50, carol Mun/Landing 50, bogdan Mun/Flyby 50, bogdan Mun/Landing 60", true,
            "Bogdan: 3 milestones while you were away; Carol: Mun landing, day 50 (2nd)")]
        [InlineData("ana Duna/Orbit 30, ana Duna/Landing 30, bogdan Mun/Orbit 50, carol Mun/Landing 50, ana Duna/Flyby 30", false,
            "Bogdan: Mun orbit, day 50 (2nd); Carol: Mun landing, day 50 (2nd); Space Race: 3 firsts became yours - see the Space Race window")]
        [InlineData("ana Duna/Orbit 30, bogdan Mun/Orbit 50, carol Mun/Landing 50", false,
            "Bogdan: Mun orbit, day 50 (2nd); Carol: Mun landing, day 50 (2nd); Duna orbit is yours: day 30 beats Bogdan's day 40")]
        public void ThingsOfSeveralPlayers_AreGatheredForEach(string flown, bool away, string said)
        {
            var world = new BoardFixture();
            world.Of(Carol);
            foreach (string mine in new[] { "Mun/Orbit", Landing, "Mun/Flyby" })
                Add(world, "ana 42", mine);
            foreach (string theirs in new[] { "Duna/Orbit", "Duna/Landing", "Duna/Flyby" })
                Add(world, "bogdan 40", theirs);
            RaceTold told = Told(world.Board());
            foreach (string[] date in flown.Split(new[] { ", " }, StringSplitOptions.None).Select(d => d.Split(' ')))
                Add(world, date[0] + " " + date[2], date[1]);
            RaceNews news = Since(told, world.Board(), away);
            Assert.Equal(said, string.Join("; ", Texts(news)));
            Assert.Empty(Since(RaceTold.Read(news.Told.Write()), world.Board(), away).Messages);
        }

        // A rival's folder that cannot be read now is no withdrawal, and the change is told when it can again.
        [Fact]
        public void AHolderWhoseStandingIsNotThere_HasLostNothing()
        {
            RaceTold told = Told(World("ana 42, bogdan 30"));
            RaceNews news = Since(told, new BoardFixture().Reached(Ana, Landing, Day(42)).Board());
            Assert.Empty(news.Messages);
            Assert.Same(told, news.Told);
            Assert.Equal(new[] { "Mun landing is yours now: day 42" }, Texts(Since(news.Told, World("ana 42"))));
        }

        [Fact]
        public void TheLogNamesEveryChange_WithIdsAndTheDate()
        {
            Assert.Equal(new[] { "Holder changed: milestone=Mun/Landing from=bogdan to=carol ut=" + Day(31).ToString("R", CultureInfo.InvariantCulture) },
                Since(Told(World("bogdan 40")), World("bogdan 40, carol 31")).Changes);
            Assert.EndsWith("from=none to=ana ut=3600", Since(Told(World("")), World("ana 1")).Changes.Single());
            Assert.EndsWith("from=ana to=none ut=none", Since(Told(World("ana 1")), World("")).Changes.Single());
        }

        /// <summary>The place would be wrong without a player who is there, so a first date in their row waits for them.</summary>
        [Fact]
        public void AFirstDate_BesideAHolderWhoIsNotThere_IsToldWhenTheyAre()
        {
            RaceTold told = Told(World("carol 30"));
            var world = new BoardFixture();
            world.Of(Ana);
            RaceNews news = Since(told, world.Reached(Bogdan, Landing, Day(42)).Board());
            Assert.Empty(news.Messages);
            Assert.Same(told, news.Told);
            Assert.Equal(new[] { "Bogdan: Mun landing, day 42 (2nd)" }, Texts(Since(news.Told, World("carol 30, bogdan 42"))));
        }

        /// <summary>After a rewind it is flown again, on another day: it was news once.</summary>
        [Fact]
        public void ADateThatWasTakenBack_IsNoFirstTimeAgain()
        {
            RaceNews gone = Since(Told(World("ana 30, bogdan 42")), World("ana 30"));
            Assert.Empty(gone.Messages);
            RaceNews again = Since(RaceTold.Read(gone.Told.Write()), World("ana 30, bogdan 41"));
            Assert.Empty(again.Messages);
            Assert.Empty(again.Reached);
        }

        /// <summary>A date that gets no points is told when it gets some.</summary>
        [Fact]
        public void ADateThatDoesNotCount_IsNotTold()
        {
            var world = new BoardFixture().Reached(Ana, Landing, Day(30));
            RaceTold told = Told(Of(world, Bogdan).Board());
            world.Reached(Bogdan, Landing, Day(42)).With(Bogdan, ToolKind.CheatTeleport, Day(42) - 50);
            Assert.Empty(Since(told, world.Board()).Messages);
            world.Reached(Bogdan, Landing, Day(45));
            Assert.Equal(new[] { "Bogdan: Mun landing, day 45 (2nd)" }, Texts(Since(told, world.Board())));
        }

        private static BoardFixture Of(BoardFixture world, string player)
        {
            world.Of(player);
            return world;
        }

        [Fact]
        public void SpaceItself_HasNoWorldInItsName()
        {
            Assert.Equal(new[] { "Bogdan: Space, day 31 (2nd)" },
                Texts(Since(Told(World("ana 30", "ReachedSpace")), World("ana 30, bogdan 31", "ReachedSpace"))));
        }

        /// <summary>A save of a build without this: what is there is no news, and what comes next is.</summary>
        [Fact]
        public void ANoteOfAnOlderBuild_ReadsAsIfAllWasTold()
        {
            ConfigNode older = Told(World("ana 42")).Write();
            Assert.Equal(new[] { "REACHED", "ROW" }, older.GetNodes().Select(n => n.name).OrderBy(n => n, StringComparer.Ordinal));
            older.RemoveNodes("REACHED");
            RaceNews news = Since(RaceTold.Read(older), World("ana 42, carol 50"));
            Assert.Empty(news.Messages);
            Assert.Empty(news.Reached);
            Assert.Equal(new[] { "Bogdan: Mun landing, day 60 (3rd)" },
                Texts(Since(RaceTold.Read(news.Told.Write()), World("ana 42, carol 50, bogdan 60"))));
            // The change of hands goes by what that build noted.
            Assert.Equal(new[] { "Bogdan took Mun landing: day 30 beats your day 42" }, Texts(Since(RaceTold.Read(older), World("ana 42, bogdan 30"))));
        }

        /// <summary>The player who did it; stock's own color for this player, and for two at once.</summary>
        [Theory]
        [InlineData("ana 42", "ana 42, bogdan 30", 1)]
        [InlineData("ana 42", "ana 42, bogdan 42", 1)]
        [InlineData("ana 42", "ana 42, carol 50", 2)]
        [InlineData("bogdan 40", "bogdan 40, ana 31", -1)]
        [InlineData("bogdan 30", "ana 30, bogdan 30", -1)]
        [InlineData("ana 42, bogdan 42", "ana 42", -1)]
        [InlineData("ana 42", "ana 42, bogdan 30, carol 30", -1)]
        public void AMessage_HasTheColorOfWhoDidIt(string before, string after, int look)
        {
            Assert.Equal(look, Since(Told(World(before)), World(after)).Messages.Single().Look);
        }

        [Fact]
        public void TheColor_IsRichTextOnTheScreen_AndBesideTheWordsInTheLog()
        {
            var message = new RaceMessage("Bogdan: Mun landing, day 31 (2nd)", 3);
            Assert.Equal("<color=#3FA9F5>Bogdan: Mun landing, day 31 (2nd)</color>", message.ForScreen());
            Assert.Equal("Bogdan: Mun landing, day 31 (2nd) color=#3FA9F5", message.ForLog());
            RaceMessage plain = "Mun landing is yours now: day 42";
            Assert.Equal(plain.Text, plain.ForScreen());
            Assert.Equal(plain.Text, plain.ForLog());
        }

        [Fact]
        public void TheLogNamesEveryFirstDate_AlsoWhenTheMessageIsAboutTheChange()
        {
            Assert.Equal(new[] { "First reached: milestone=Mun/Landing player=bogdan ut=" + Day(30).ToString("R", CultureInfo.InvariantCulture) + " place=1",
                "First reached: milestone=Mun/Landing player=carol ut=" + Day(50).ToString("R", CultureInfo.InvariantCulture) + " place=3" },
                Since(Told(World("ana 42")), World("ana 42, bogdan 30, carol 50")).Reached);
            Assert.Empty(Since(Told(World("")), World("ana 42")).Reached);
        }

        [Fact]
        public void EveryFirstOfTheLadder_HasItsOwnName()
        {
            RaceLadder ladder;
            Assert.True(RaceLadder.TryGet(RaceFormat.LadderStandard1, out ladder));
            List<string> names = ladder.Rows.Select(r => MilestoneWords.WithWorld(r.Id)).ToList();
            Assert.Equal(names.Count, names.Distinct().Count());
            Assert.All(names, name => Assert.DoesNotContain("/", name));
            Assert.Contains("Reach space", names);
            Assert.Contains("Home from Mun orbit", names);
            Assert.Contains("Mun surface walk", names);
        }

        [Fact]
        public void WhatWasTold_IsReadBack_AndARowThatDoesNotReadIsLeftOut()
        {
            ConfigNode node = Told(World("ana 42, bogdan 42")).Write();
            node.AddNode("ROW").AddValue("id", "Mun/Orbit");
            RaceTold told = RaceTold.Read(node);
            Assert.Equal(new[] { Ana, Bogdan }, told.Of(Landing).Holders);
            Assert.Equal(Day(42), told.Of(Landing).UT);
            Assert.Single(told.Rows);
            Assert.Equal(new[] { Bogdan }, told.Reached.Keys);
            Assert.Equal(new[] { Landing }, told.Reached[Bogdan]);
            node.GetNode("REACHED").AddNode("PLAYER").AddValue("rows", "Mun/Orbit");
            Assert.Single(RaceTold.Read(node).Reached);
            Assert.Null(RaceTold.Read(null));
            Assert.Empty(RaceTold.Read(new ConfigNode("TOLD")).Rows);
        }

        // What another player wrote is shown on this screen.
        [Fact]
        public void ANameInAMessage_IsCleanAndCut()
        {
            var world = new BoardFixture().Reached(Ana, Landing, Day(42));
            world.Of(Bogdan).Look.DisplayName = "<b>Bogdan the Unstoppable";
            RaceTold told = Told(world.Board());
            world.Reached(Bogdan, Landing, Day(30));
            Assert.Equal("bBogdan took Mun landing: day 30 beats your day 42", Texts(Since(told, world.Board())).Single());
        }

        // ------------------------------------------------------------------ the end (R6-08)

        /// <summary>The final board of a world written as in <see cref="World"/>; "carol -" is not on it.</summary>
        private static RaceFinal Final(string dates, params string[] absent)
        {
            var world = new BoardFixture();
            foreach (string player in new[] { Ana, Bogdan, Carol }.Except(absent))
                world.Of(player);
            Add(world, dates, Landing);
            var race = new RaceManifest { LadderId = RaceFormat.LadderStandard1, EndRealTime = new DateTime(2027, 1, 1, 0, 0, 0, DateTimeKind.Utc) };
            var players = world.Board().Players.ToList();
            foreach (RacePlayerRecord player in players)
                player.BeforeEnd = player.Applied;
            return RaceFinals.Only(race, players, null, race.EndRealTime.Value);
        }

        private static RaceNews After(RaceTold told, RaceBoard now, RaceFinal final)
        {
            return RaceMessages.Since(told, now, Ana, GameCalendar.StockKerbin, true, final);
        }

        private static RaceTold NextGame(RaceTold told)
        {
            return RaceTold.Read(told.Write());
        }

        [Theory]
        [InlineData("bogdan 40, ana 42", "The game has ended: Bogdan wins")]
        [InlineData("ana 42", "The game has ended: you win")]
        [InlineData("bogdan 40, carol 40", "The game has ended: Bogdan and Carol are joint winners")]
        [InlineData("bogdan 40, ana 40", "The game has ended: you and Bogdan are joint winners")]
        [InlineData("", "The game has ended: nobody has points")]
        public void TheEndIsSaidOnce_AlsoAWeekLate(string dates, string said)
        {
            RaceBoard board = World(dates);
            foreach (RaceTold told in new[] { null, Told(board), Told(World("ana 1")) })
            {
                RaceNews news = After(told, board, Final(dates));
                Assert.Equal(new[] { said }, Texts(news));
                Assert.Empty(After(news.Told, board, Final(dates)).Messages);
                Assert.Same(news.Told, After(news.Told, board, Final(dates)).Told);
                Assert.Empty(After(NextGame(news.Told), board, Final(dates)).Messages);
            }
        }

        [Theory]
        [InlineData("ana 42, carol 40", "A late share changed the final board: Carol wins now")]
        [InlineData("ana 42, bogdan 42", "A late share changed the final board: you and Bogdan are joint winners now")]
        [InlineData("ana 41", "A late share changed the final board")]
        [InlineData("ana 42", null)]
        [InlineData("ana 42, bogdan 43", "A late share changed the final board")]
        public void ALateShare_IsSaidOnce_WhenItChangesTheFinalBoard(string late, string said)
        {
            RaceBoard board = World("ana 42");
            RaceTold told = NextGame(After(Told(board), board, Final("ana 42")).Told);
            RaceNews news = After(told, World(late), Final(late));
            Assert.Equal(said != null ? new[] { said } : new string[0], Texts(news));
            Assert.Empty(After(NextGame(news.Told), World(late), Final(late)).Messages);
        }

        /// <summary>The window shows them, and the log.</summary>
        [Fact]
        public void AfterTheEnd_AFirstThatChangesHands_IsToldWhenTheGameGoesOn()
        {
            RaceBoard board = World("ana 42");
            RaceTold told = After(Told(board), board, Final("ana 42")).Told;
            RaceNews news = After(told, World("ana 42, bogdan 30"), Final("ana 42"));
            Assert.Empty(news.Messages);
            Assert.Empty(news.Changes);
            Assert.Same(told, news.Told);

            news = After(told, World("ana 42, bogdan 30"), null);
            Assert.Single(news.Changes);
            Assert.NotEmpty(news.Messages);
            Assert.NotNull(news.Told.End);
            Assert.True(news.Told.Reached.ContainsKey(Bogdan));
        }

        /// <summary>A player whose file does not read for a while: the next look has it again.</summary>
        [Fact]
        public void APlayerMissingFromTheFinalBoard_IsNoNews()
        {
            RaceBoard board = World("bogdan 40, ana 42");
            RaceTold told = After(null, board, Final("bogdan 40, ana 42")).Told;
            RaceNews news = After(told, board, Final("ana 42", Bogdan));
            Assert.Empty(news.Messages);
            Assert.Same(told, news.Told);
            Assert.Equal(new[] { "The game has ended: Carol wins" }, Texts(After(null, board, Final("carol 9", Bogdan))));
        }
    }
}
