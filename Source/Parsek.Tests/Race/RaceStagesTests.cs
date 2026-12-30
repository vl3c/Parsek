using System;
using System.Collections.Generic;
using System.Linq;
using Parsek.Tests.Generators;
using Xunit;
using static Parsek.Tests.Race.BoardFixture;

namespace Parsek.Tests.Race
{
    /// <summary>The ends of a game as one line (multiplayer R7-16; design 7.10 "Stages"), and what the file and the window say of them.</summary>
    public class RaceStagesTests
    {
        private static readonly DateTime First = new DateTime(2027, 1, 10, 20, 0, 0, DateTimeKind.Utc);
        private static readonly DateTime Second = First.AddDays(30), Third = First.AddDays(60);

        private static StageRow Row(string by, DateTime from, DateTime to, params object[] counted)
        {
            var row = new StageRow { By = by, From = from, To = to, MadeAt = from.AddHours(1) };
            for (int i = 0; i < counted.Length; i += 2)
                row.Counted[(string)counted[i]] = new CountingShare { Seq = (int)counted[i + 1], Proof = "proof" + counted[i + 1] };
            return row;
        }

        private static Standing Of(string player, params StageRow[] rows)
        {
            var standing = new Standing { PlayerId = player, Seq = 9 };
            standing.Stages.AddRange(rows);
            return standing;
        }

        private static string Line(IEnumerable<Standing> newest)
        {
            RaceStages stages = RaceStages.Of(First, newest);
            return string.Join(" ", stages.Extensions.Select(e => e.By + ">" + (e.To - First).TotalDays + "(" + string.Join(",", e.Counted.Select(c => c.Key + c.Value.Seq)) + ")"));
        }

        private static IEnumerable<List<T>> Orders<T>(List<T> of)
        {
            if (of.Count <= 1)
                return new[] { of };
            return of.SelectMany((first, i) => Orders(of.Where((x, j) => j != i).ToList()).Select(rest => new[] { first }.Concat(rest).ToList()));
        }

        private static void AssertLine(string expected, params Standing[] newest)
        {
            foreach (List<Standing> order in Orders(newest.ToList()))
                Assert.Equal(expected, Line(order));
        }

        [Fact]
        public void WithoutAnExtension_TheEndIsTheGamesOwn()
        {
            RaceStages stages = RaceStages.Of(First, new[] { Of(Ana), null });
            Assert.Equal(First, stages.CurrentEnd);
            Assert.Equal(1, stages.CurrentStage);
            Assert.Null(stages.KeptAfter(Ana));
            stages = RaceStages.Of(null, new[] { Of(Ana, Row(Ana, First, Second)) });
            Assert.Null(stages.CurrentEnd);
            Assert.Empty(stages.Extensions);
        }

        [Fact]
        public void OfTwoAtOnce_TheEarlierHolds_AndTheLowerNumberCounts()
        {
            AssertLine("bogdan>30(ana3,bogdan7,carol2)",
                Of(Ana, Row(Ana, First, Third, Ana, 3, Bogdan, 7, Carol, 2)), Of(Bogdan, Row(Bogdan, First, Second, Ana, 4, Bogdan, 7, Carol, 4)), Of(Carol));
            // The same end twice.
            AssertLine("ana>30(ana3,bogdan7)", Of(Ana, Row(Ana, First, Second, Ana, 3)), Of(Bogdan, Row(Bogdan, First, Second, Bogdan, 7)));
        }

        /// <summary>What a player's own standing says of an end holds for that player against all others, also that nothing counts.</summary>
        [Fact]
        public void WhatThePlayersOwnSays_Counts()
        {
            AssertLine("ana>30(bogdan8,carol2)", Of(Ana, Row(Ana, First, Second, Bogdan, 7, Carol, 2)), Of(Bogdan, Row(Ana, First, Second, Ana, 1, Bogdan, 8, Carol, 3)));
        }

        [Fact]
        public void OneNumberWithTwoProofs_IsTheSameOneEverywhere()
        {
            StageRow one = Row(Ana, First, Second, Ana, 3), other = Row(Bogdan, First, Second);
            other.Counted[Ana] = new CountingShare { Seq = 3, Proof = "a-smaller-one" };
            foreach (var order in new[] { new[] { Of(Carol, one), Of(Bogdan, other) }, new[] { Of(Bogdan, other), Of(Carol, one) } })
                Assert.Equal("a-smaller-one", RaceStages.Of(First, order).Extensions[0].Counted[Ana].Proof);
        }

        [Fact]
        public void AnEndThatWasGoneOnFrom_HoldsBeforeAnEarlierOne()
        {
            AssertLine("ana>30() bogdan>60()",
                Of(Ana, Row(Ana, First, Second), Row(Bogdan, Second, Third)), Of(Carol, Row(Carol, First, First.AddDays(8))), Of(Bogdan, Row(Ana, First, Second)));
        }

        [Fact]
        public void UntilEverybodyListsTheEnd_NewerStandingsAreKept()
        {
            StageRow row = Row(Ana, First, Second, Ana, 3);
            RaceStages stages = RaceStages.Of(First, new[] { Of(Ana, row), Of(Bogdan) });
            Assert.Equal(3, stages.KeptAfter(Ana));
            Assert.Equal(0, stages.KeptAfter(Bogdan));
            Assert.Null(RaceStages.Of(First, new[] { Of(Ana, row), Of(Bogdan, row) }).KeptAfter(Ana));
            Standing stopped = Of(Bogdan);
            stopped.Stopped = true;
            Assert.Null(RaceStages.Of(First, new[] { Of(Ana, row), stopped }).KeptAfter(Ana));
        }

        // ------------------------------------------------------------------ the file

        private static readonly string Me = InMemoryRaceFolder.PlayerId('1'), Rival = InMemoryRaceFolder.PlayerId('2');
        private static readonly string Proof = RaceHash.Proof256(new byte[] { 1 }), OtherProof = RaceHash.Proof256(new byte[] { 2 });

        private static Standing WithStages()
        {
            Standing standing;
            Assert.True(StandingCodec.TryRead(StandingBuilder.Bytes(StandingBuilder.Node(7, new byte[] { 1, 2, 3 })), out standing, out _));
            standing.Stopped = true;
            standing.Counts = new StandingCounts { At = Second, Share = new CountingShare { Seq = 6, Proof = Proof } };
            var row = new StageRow { From = First, To = Second, By = Rival, MadeAt = First.AddHours(3) };
            row.Counted[Me] = new CountingShare { Seq = 4, Proof = Proof };
            row.Counted[Rival] = new CountingShare { Seq = 9, Proof = OtherProof };
            standing.Stages.Add(row);
            standing.Next = new StageChoice { From = Second, To = Third };
            return standing;
        }

        private static Standing Back(Standing standing, out string reason)
        {
            Standing back;
            return StandingCodec.TryRead(StandingCodec.Write(standing, 1), out back, out reason) ? back : null;
        }

        [Fact]
        public void AllThatAStandingSaysOfEnds_ComesBack()
        {
            Standing standing = WithStages(), back = Back(standing, out _);
            Assert.True(back.Stopped);
            Assert.Equal(standing.Counts.At, back.Counts.At);
            Assert.Equal(standing.Counts.Share, back.Counts.Share);
            StageRow row = Assert.Single(back.Stages);
            Assert.Equal(new object[] { First, Second, Rival, First.AddHours(3) }, new object[] { row.From, row.To, row.By, row.MadeAt });
            Assert.Equal(standing.Stages[0].Counted, row.Counted);
            Assert.Equal(new[] { Second, Third }, new[] { back.Next.From, back.Next.To });
            Assert.Equal(StandingCodec.Write(standing, 1), StandingCodec.Write(back, 1));

            // It joined after the end.
            standing.Counts.Share = new CountingShare();
            back = Back(standing, out _);
            Assert.Equal(0, back.Counts.Share.Seq);
            Assert.Null(back.Counts.Share.Proof);
        }

        /// <summary>A new end alone makes a share; so does stopping.</summary>
        [Fact]
        public void ADigest_ChangesWithANewEnd_AndWithStopping()
        {
            Standing standing = WithStages();
            var digests = new HashSet<string> { StandingCodec.Digest(standing) };
            standing.Stopped = false;
            Assert.True(digests.Add(StandingCodec.Digest(standing)));
            standing.Next = null;
            Assert.True(digests.Add(StandingCodec.Digest(standing)));
            standing.Stages.Clear();
            Assert.True(digests.Add(StandingCodec.Digest(standing)));
        }

        [Fact]
        public void WhatCannotBe_IsRefused()
        {
            string reason;
            Standing standing = WithStages();
            standing.Counts.Share.Seq = standing.Seq;
            Assert.Null(Back(standing, out reason));
            Assert.Contains("seq", reason);
            standing = WithStages();
            standing.Stages[0].To = First;
            Assert.Null(Back(standing, out reason));
            standing = WithStages();
            standing.Next.To = Second;
            Assert.Null(Back(standing, out reason));
            standing = WithStages();
            standing.Stages[0].By = "../x";
            Assert.Null(Back(standing, out reason));
            standing = WithStages();
            standing.Stages[0].Counted[Me] = new CountingShare { Seq = 4, Proof = "short" };
            Assert.Null(Back(standing, out reason));
        }

        /// <summary>
        /// A made-up file with thousands of ends: refused, and what others would write after it stays readable. Without the
        /// limit every player's next standing had them all, until it was too long to share.
        /// </summary>
        [Fact]
        public void OneFileCannotHaveEndsWithoutEnd()
        {
            string reason;
            Standing standing = Chain(Rival, RaceStages.MostExtensions + 1);
            Assert.Equal(RaceStages.MostExtensions + 1, Back(standing, out reason).Stages.Count);
            Assert.Null(Back(Chain(Rival, RaceStages.MostExtensions + 2), out reason));
            Assert.Equal("too-many-rows", reason);

            RaceStages line = RaceStages.Of(First, new[] { standing, Of(Me) });
            Assert.Equal(RaceStages.MostExtensions, line.Extensions.Count);
            Standing next = WithStages();
            next.Stages.Clear();
            next.Stages.AddRange(line.Extensions);
            next.Stages.Add(line.Extend(new RacePlayerRecord[0], line.CurrentEnd.Value.AddDays(7), Me, line.CurrentEnd.Value));
            Assert.NotNull(Back(next, out reason));
        }

        [Fact]
        public void OneFileCannotCountPlayersWithoutEnd()
        {
            string reason;
            Standing standing = WithStages();
            Count(standing.Stages[0], '3', RaceStages.MostCounted + 1);
            Assert.Equal(RaceStages.MostCounted + 1, Back(standing, out reason).Stages[0].Counted.Count);
            Count(standing.Stages[0], '3', RaceStages.MostCounted + 2);
            Assert.Null(Back(standing, out reason));
            Assert.Equal("too-many-rows", reason);

            // Two such files together: those who share are kept, whatever their ids are.
            StageRow one = Row(Rival, First, Second), other = Row(Rival, First, Second);
            Count(one, '3', RaceStages.MostCounted);
            Count(other, '4', RaceStages.MostCounted);
            string last = InMemoryRaceFolder.PlayerId('f');
            StageRow own = Row(Rival, First, Second);
            own.Counted[last] = new CountingShare { Seq = 4, Proof = Proof };
            StageRow joined = Assert.Single(RaceStages.Of(First, new[] { Of(Me, one), Of(Rival, other), Of(last, own) }).Extensions);
            Assert.Equal(RaceStages.MostCounted, joined.Counted.Count);
            Assert.True(joined.Counted.ContainsKey(last));
        }

        private static Standing Chain(string player, int ends)
        {
            Standing standing = WithStages();
            standing.PlayerId = player;
            standing.Stages.Clear();
            for (int i = 0; i < ends; i++)
                standing.Stages.Add(new StageRow { From = First.AddDays(7 * i), To = First.AddDays(7 * (i + 1)), By = Rival, MadeAt = First.AddDays(7 * i) });
            return standing;
        }

        private static void Count(StageRow row, char kind, int players)
        {
            row.Counted.Clear();
            for (int i = 0; i < players; i++)
                row.Counted["p_" + new string(kind, 30) + i.ToString("x2")] = new CountingShare { Seq = 4, Proof = Proof };
        }

        // ------------------------------------------------------------------ the words

        private static RacePlayerBlock Player(string name, int points, int gained)
        {
            return new RacePlayerBlock { PlayerId = name, DisplayName = name, IsLocal = name == "Vera", Points = RacePoints.FromWhole(points), Gained = RacePoints.FromWhole(gained) };
        }

        private static SpaceRaceView After(int stage)
        {
            RacePlayerBlock ana = Player("Ana", 191, stage == 1 ? 122 : 69), bogdan = Player("Bogdan", 184, stage == 1 ? 69 : 115), vera = Player("Vera", 31, 31);
            var view = new SpaceRaceView { Leaders = new List<RacePlayerBlock> { ana } };
            view.Players.AddRange(new[] { ana, bogdan, vera });
            var last = new RaceStageView { Stage = stage, End = First, Winners = new List<RacePlayerBlock> { stage == 1 ? ana : bogdan },
                IsSettled = true, Missing = new List<string>(), Others = new List<RacePlayerBlock> { stage == 1 ? bogdan : ana, vera } };
            view.Stages.Add(last);
            return view;
        }

        [Fact]
        public void TheDialog_SaysWhoWon_AndWhoIsMissing()
        {
            var nobody = new List<string>();
            Assert.Equal("The game has ended. Ana wins with 122 points. Bogdan 69, Vera 31.", SpaceRaceText.AtTheEnd(After(1), nobody));
            SpaceRaceView waits = After(1);
            waits.Stages[0].IsSettled = false;
            Assert.Equal("The game has ended. So far Ana leads with 122 points. Bogdan 69, Vera 31.\nBogdan has not synced since the end, so this can still change.",
                SpaceRaceText.AtTheEnd(waits, new List<string> { "Bogdan" }));
            Assert.DoesNotContain("synced since", SpaceRaceText.AtTheEnd(waits, new List<string> { "Vera" }));
            Assert.EndsWith(": so far Ana leads, 122 points", SpaceRaceText.StageLine(waits.Stages[0]));
            waits.Stages[0].Winners.Add(waits.Players[1]);
            Assert.Equal("So far Ana and Bogdan lead, 122 points each.", SpaceRaceText.Winner(waits));
            waits.Stages[0].Winners.Clear();
            Assert.Equal("So far nobody has points.", SpaceRaceText.Winner(waits));
            Assert.Equal("Stage 2 has ended. Bogdan wins this stage with 115 points. Ana 69, Vera 31.\nWhole game: Ana leads with 191 points.",
                SpaceRaceText.AtTheEnd(After(2), nobody));
        }

        [Fact]
        public void TheDialog_SaysWhatWasChosen()
        {
            SpaceRaceView view = After(1);
            string until = RaceSetupText.LocalTime(Second);
            var offer = new StageOffer { By = "Ana", To = Second };
            Assert.Equal("", SpaceRaceText.Choices(view, null, null, First));
            Assert.Equal("Ana wants to play another stage, until " + until + ".", SpaceRaceText.Choices(view, null, offer, First));
            Assert.Equal("You chose another stage, until " + until + ". It starts when one more player chooses it too.", SpaceRaceText.Choices(view, Second, null, First));
            Assert.Contains("less than a week away", SpaceRaceText.Choices(view, Second, null, Second.AddDays(-1)));
            Assert.Equal(SpaceRaceText.PlayStageAbout, SpaceRaceText.PlayStageDoes(null, null));
            Assert.Equal(SpaceRaceText.PlayStageAgain, SpaceRaceText.PlayStageDoes(Second, null));
            Assert.Equal("Starts it now for everybody, until " + until + ". Everybody starts at 0 points.", SpaceRaceText.PlayStageDoes(null, offer));
            offer.To = null;
            Assert.Equal("Ana wants to play another stage. The end date has to be a new one.", SpaceRaceText.Choices(view, null, offer, First));
            Assert.Equal(SpaceRaceText.PlayStageNow, SpaceRaceText.PlayStageDoes(Second, offer));
        }

        [Fact]
        public void TheWindow_NamesTheWinnersOfAStage_AndOfTheWholeGame()
        {
            SpaceRaceView view = After(2);
            Assert.Equal("Bogdan wins this stage with 115 points. Whole game: Ana leads with 191 points.", SpaceRaceText.Winner(view));
            Assert.Equal("Whole game: Ana leads, 191 points", SpaceRaceText.WholeGame(view));
            RaceStageView stage = view.Stages[0];
            Assert.Equal("To " + First.ToLocalTime().ToString("d MMM yyyy", System.Globalization.CultureInfo.InvariantCulture) + ": Bogdan won, 115 points", SpaceRaceText.StageLine(stage));
            Assert.Equal("Ana 69, Vera 31. Click to see the board as it was then.", SpaceRaceText.StageLineHover(stage, false));
            stage.Winners.Clear();
            Assert.EndsWith(": nobody gained points", SpaceRaceText.StageLine(stage));
        }

        // catches: a button whose date the page then refuses, also where the clocks go forward on the way.
        [Theory]
        [InlineData("2027-01-11 12:00", "1 week", "2027-01-18 20:00")]
        [InlineData("2027-01-11 19:00", "1 week", "2027-01-18 20:00")]
        [InlineData("2027-01-11 19:01", "1 week", "2027-01-19 20:00")]
        [InlineData("2027-03-22 19:30", "1 week", "2027-03-30 20:00")]
        [InlineData("2026-12-30 12:00", "1 month", "2027-01-30 20:00")]
        [InlineData("2027-01-11 23:59", "1 month", "2027-02-12 20:00")]
        [InlineData("2027-01-31 12:00", "1 month", "2027-02-28 20:00")]
        [InlineData("2026-11-30 12:00", "3 months", "2027-02-28 20:00")]
        [InlineData("2027-01-11 12:00", "3 months", "2027-04-11 20:00")]
        public void AButtonOfTheEnd_FillsInAnEveningThatCanBeSet(string clock, string button, string expected)
        {
            DateTime now = DateTime.ParseExact(clock, "yyyy-MM-dd HH:mm", System.Globalization.CultureInfo.InvariantCulture);
            string filled = RaceSetupText.EndIn(RaceSetupText.EndButtons.Single(b => b.Key == button).Value, now);
            Assert.Equal(expected, filled);
            Assert.True(RaceSetupText.TryReadEnd(filled, out DateTime? end));
            Assert.True(RaceStages.IsStageLength(end.Value, DateTime.SpecifyKind(now, DateTimeKind.Local).ToUniversalTime()));
            Assert.True(RaceSetupText.TryReadEnd(RaceSetupText.NeverEnds, out end));
            Assert.Null(end);
        }

        [Fact]
        public void TheEndThatIsOffered_CanBeSet()
        {
            var now = new DateTime(2027, 1, 11, 23, 59, 0, DateTimeKind.Local);
            string offered = RaceSetupText.EndToOffer(now);
            DateTime? end;
            Assert.Equal("2027-02-08 20:00", offered);
            Assert.True(RaceSetupText.TryReadEnd(offered, out end));
            Assert.True(RaceStages.IsStageLength(end.Value, now.ToUniversalTime()));
            Assert.False(RaceStages.IsStageLength(First.AddDays(7).AddSeconds(-1), First));
            Assert.False(RaceStages.IsStageLength(First.AddDays(185), First));
        }
    }
}
