using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using Xunit;
using static Parsek.Tests.Race.BoardFixture;

namespace Parsek.Tests.Race
{
    /// <summary>The words when a first changes hands (multiplayer R4-07, rows M1 to M12 of its plan).</summary>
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
            foreach (string player in new[] { Ana, Bogdan, Carol })
                world.Of(player);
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
            return string.Join("; ", news.Messages);
        }

        [Theory]
        [InlineData("ana 42", "ana 42, bogdan 30", "Bogdan took Mun Landing: day 30 beats your day 42")] // M1, M11
        [InlineData("ana 42, bogdan 30", "ana 42", "Mun Landing is yours now: day 42")] // M2
        [InlineData("ana 42", "ana 42, bogdan 42", "Bogdan matched your day 42 on Mun Landing: you share its points")] // M3
        [InlineData("bogdan 40", "bogdan 40, ana 31", "Mun Landing is yours: day 31 beats Bogdan's day 40")] // M4
        [InlineData("bogdan 40", "bogdan 40, carol 31", "")] // M5
        [InlineData("", "ana 42", "")] // M8
        [InlineData("ana 42, bogdan 30", "ana 42, bogdan 29", "")] // M9
        [InlineData("ana 42, bogdan 42", "ana 42", "Bogdan no longer shares Mun Landing with you")]
        [InlineData("ana 42, bogdan 42", "ana 42, bogdan 30", "Bogdan took Mun Landing: day 30 beats your day 42")]
        [InlineData("ana 42, bogdan 42", "ana 31, bogdan 42", "Mun Landing is yours: day 31 beats Bogdan's day 42")]
        [InlineData("ana 42", "ana 30, bogdan 30", "You share Mun Landing with Bogdan: day 30")]
        [InlineData("bogdan 30", "ana 30, bogdan 30", "You share Mun Landing with Bogdan: day 30")]
        [InlineData("ana 42", "ana 42, bogdan 30, carol 30", "Bogdan and Carol took Mun Landing: day 30 beat your day 42")]
        [InlineData("ana 42, bogdan 42", "ana 42, bogdan 42, carol 42", "Carol matched your day 42 on Mun Landing: you share its points")]
        // The player's own date is gone (a rewind of the flight): nothing of theirs was beaten.
        [InlineData("ana 42, bogdan 50", "bogdan 50", "Bogdan now holds Mun Landing: day 50")]
        [InlineData("ana 42, bogdan 42", "", "")]
        // Nobody else's business: a better date of a first that was this player's alone.
        [InlineData("ana 42", "ana 31", "")]
        [InlineData("ana 42, bogdan 50", "ana 42, bogdan 45", "")]
        public void AFirstThatChangesHands(string before, string after, string said)
        {
            Assert.Equal(said, Said(before, after));
        }

        /// <summary>A date "no retakes" keeps from the first can be the earlier one: it beats nothing and is not beaten.</summary>
        [Theory]
        [InlineData(Ana, Bogdan, "Bogdan now holds Mun Landing: day 40")]
        [InlineData(Bogdan, Ana, "Mun Landing is yours now: day 40")]
        public void ADateThatCameTooLateForTheFirst_IsNotCompared(string late, string other, string said)
        {
            var world = new BoardFixture { NoRetakes = true };
            world.ReachedSince(late, Landing, 29 * 21600, 1).Of(other);
            RaceTold told = Told(world.Board());
            world = new BoardFixture { NoRetakes = true };
            world.ReachedSince(other, Landing, 39 * 21600, 2).ReachedSince(late, Landing, 19 * 21600, 5).Saw(late, 5, other, 2);
            Assert.Equal(new[] { said }, Since(told, world.Board()).Messages);
        }

        // M10. The day is the same, so the time of day says who was first.
        [Fact]
        public void TwoDatesOfOneDay_HaveTheirTime()
        {
            var before = new BoardFixture().Reached(Ana, Landing, 41 * 21600 + 7200);
            before.Of(Bogdan);
            RaceTold told = Told(before.Board());
            before.Reached(Bogdan, Landing, 41 * 21600 + 3605.9);
            Assert.Equal(new[] { "Bogdan took Mun Landing: day 42, 1:00:05 beats your day 42, 2:00:00" }, Since(told, before.Board()).Messages);
        }

        // M6. A newcomer, or a save whose files were rebuilt.
        [Fact]
        public void WithNothingToldYet_NothingIsSaid()
        {
            RaceNews news = Since(null, World("ana 42, bogdan 30"), away: true);
            Assert.Empty(news.Messages);
            Assert.Empty(news.Changes);
            Assert.Equal(new[] { Bogdan }, news.Told.Of(Landing).Holders);
        }

        // M7, M12.
        [Theory]
        [InlineData(2, false, null)]
        [InlineData(3, false, "Space Race: 3 firsts changed hands - see the Space Race window")]
        [InlineData(5, true, "While you were away 5 firsts changed hands - see the Space Race window")]
        public void MoreThanTwo_BecomeOneMessage(int changed, bool away, string said)
        {
            string[] firsts = { "Mun/Orbit", Landing, "Mun/ReturnFromSurface", "Minmus/Orbit", "Minmus/Landing" };
            var world = new BoardFixture();
            world.Of(Bogdan);
            foreach (string first in firsts)
                Add(world, "ana 42", first);
            RaceTold told = Told(world.Board());
            foreach (string first in firsts.Take(changed))
                Add(world, "bogdan 30", first);
            RaceNews news = Since(told, world.Board(), away);
            Assert.Equal(changed, news.Changes.Count);
            if (said != null)
                Assert.Equal(new[] { said }, news.Messages);
            else
                Assert.Equal(changed, news.Messages.Count);
        }

        // A rival's folder that cannot be read now is no withdrawal, and the change is told when it can again.
        [Fact]
        public void AHolderWhoseStandingIsNotThere_HasLostNothing()
        {
            RaceTold told = Told(World("ana 42, bogdan 30"));
            RaceNews news = Since(told, new BoardFixture().Reached(Ana, Landing, Day(42)).Board());
            Assert.Empty(news.Messages);
            Assert.Same(told, news.Told);
            Assert.Equal(new[] { "Mun Landing is yours now: day 42" }, Since(news.Told, World("ana 42")).Messages);
        }

        [Fact]
        public void TheLogNamesEveryChange_WithIdsAndTheDate()
        {
            Assert.Equal(new[] { "Holder changed: milestone=Mun/Landing from=bogdan to=carol ut=" + Day(31).ToString("R", CultureInfo.InvariantCulture) },
                Since(Told(World("bogdan 40")), World("bogdan 40, carol 31")).Changes);
            Assert.EndsWith("from=none to=ana ut=3600", Since(Told(World("")), World("ana 1")).Changes.Single());
            Assert.EndsWith("from=ana to=none ut=none", Since(Told(World("ana 1")), World("")).Changes.Single());
        }

        [Fact]
        public void EveryFirstOfTheLadder_HasItsOwnName()
        {
            RaceLadder ladder;
            Assert.True(RaceLadder.TryGet(RaceFormat.LadderStandard1, out ladder));
            List<string> names = ladder.Rows.Select(r => RaceMessages.NameOf(r.Id)).ToList();
            Assert.Equal(names.Count, names.Distinct().Count());
            Assert.All(names, name => Assert.DoesNotContain("/", name));
            Assert.Contains("First to Space", names);
            Assert.Contains("Mun Orbit Return", names);
            Assert.Contains("Mun Surface Walk", names);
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
            Assert.Equal("bBogdan took Mun Landing: day 30 beats your day 42", Since(told, world.Board()).Messages.Single());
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
            return RaceFinal.Compute(race, players, null, race.EndRealTime.Value);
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
        [InlineData("bogdan 40, ana 42", "The race is over: Bogdan wins")]
        [InlineData("ana 42", "The race is over: you win")]
        [InlineData("bogdan 40, carol 40", "The race is over: Bogdan and Carol are joint winners")]
        [InlineData("bogdan 40, ana 40", "The race is over: you and Bogdan are joint winners")]
        [InlineData("", "The race is over: nobody has points")]
        public void TheEndIsSaidOnce_AlsoAWeekLate(string dates, string said)
        {
            RaceBoard board = World(dates);
            foreach (RaceTold told in new[] { null, Told(board), Told(World("ana 1")) })
            {
                RaceNews news = After(told, board, Final(dates));
                Assert.Equal(new[] { said }, news.Messages);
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
            Assert.Equal(said != null ? new[] { said } : new string[0], news.Messages);
            Assert.Empty(After(NextGame(news.Told), World(late), Final(late)).Messages);
        }

        /// <summary>The window shows them, and the log.</summary>
        [Fact]
        public void AfterTheEnd_AFirstThatChangesHands_SendsNothing()
        {
            RaceBoard board = World("ana 42");
            RaceTold told = After(Told(board), board, Final("ana 42")).Told;
            RaceNews news = After(told, World("ana 42, bogdan 30"), Final("ana 42"));
            Assert.Empty(news.Messages);
            Assert.Single(news.Changes);
            Assert.NotNull(news.Told.End);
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
            Assert.Equal(new[] { "The race is over: Carol wins" }, After(null, board, Final("carol 9", Bogdan)).Messages);
        }
    }
}
