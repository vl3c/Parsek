using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;
using static Parsek.Tests.Race.BoardFixture;

namespace Parsek.Tests.Race
{
    /// <summary>
    /// What the Space Race window says beside a rival's name of their shared files, their Parsek and their parts
    /// (multiplayer R6-06; design 7.6, 7.15).
    /// </summary>
    public class RacePlayerNotesTests
    {
        private const string Start = "Shared just now. Tick to see Ana's flights, from the next scene on.";
        private static readonly DateTime Now = new DateTime(2026, 12, 23, 10, 0, 0, DateTimeKind.Utc);

        /// <summary>The header block of Ana on Bogdan's PC, with what the import says of them.</summary>
        private static RacePlayerBlock Block(Action<RivalStandingVerdict[]> change = null, string ownId = Bogdan, bool shared = true)
        {
            var players = new BoardFixture().Reached(Ana, "Mun/Orbit", Day(20)).Reached(Bogdan, "Mun/Orbit", Day(21));
            players.Of(Ana).ExportedRealTime = Now;
            var verdicts = new[] { new RivalStandingVerdict
            {
                PlayerId = Ana, Shared = shared ? players.Of(Ana) : null, Marks = new List<string>(), Disagreements = new List<string>(),
                Manifest = new PlayerManifest("race", Ana, 0, 0, Now, "Ana", true),
            } };
            change?.Invoke(verdicts);
            Standing own = players.Of(Bogdan);
            var race = new RaceManifest { LadderId = RaceFormat.LadderStandard1, Calendar = RaceCalendar.Write(GameCalendar.StockKerbin) };
            RaceBoard board = RaceBoard.Compute(race, RacePlayerRecords.Build(verdicts, Bogdan, own.Look, own), null);
            return RaceBoardPresentation.Build(board, race, ownId, _ => true).Players.Single(p => p.PlayerId == Ana);
        }

        private static string Hover(RacePlayerBlock player)
        {
            Assert.Equal((player.Notes.IsAny ? "! " : "") + player.DisplayName, SpaceRaceText.HeaderName(player));
            string hover = SpaceRaceText.NameHover(player, Now);
            Assert.InRange(hover.Length, 1, SpaceRaceText.HoverMost);
            return hover;
        }

        [Fact]
        public void WithNothingToSay_TheNameHasNoMark()
        {
            Assert.Equal(Start, Hover(Block()));
        }

        [Theory]
        [InlineData(WitnessLog.WordChanged, ": a file is not what it was.")]
        [InlineData(WitnessLog.WordTwoVersions, ": one share has two versions, as from two computers.")]
        [InlineData(WitnessLog.WordChain, ": two shares do not fit together.")]
        [InlineData(WitnessLog.WordBackwards, ": the newest share is gone.")]
        [InlineData("a-word-of-a-later-parsek", ".")]
        public void ChangedFiles_AreSaidWithTheCause_AndOfTheFolderOnly(string word, string cause)
        {
            Assert.Equal(Start + " Files in Ana's folder were changed" + cause + " The last good share counts.",
                Hover(Block(v => v[0].Marks.Add(WitnessLog.Mark(word)))));
        }

        [Fact]
        public void OfSeveralCauses_TheOneThePlayersCanActOnIsNamed()
        {
            Assert.Contains("two computers", Hover(Block(v => v[0].Marks.AddRange(new[]
                { WitnessLog.Mark(WitnessLog.WordChain), WitnessLog.Mark(WitnessLog.WordChanged), WitnessLog.Mark(WitnessLog.WordTwoVersions) }))));
        }

        [Fact]
        public void WithoutAGoodShare_NoneIsSaidToCount()
        {
            Assert.Equal("Nothing that can be used yet. Tick to see ana's flights, from the next scene on."
                + " Files in ana's folder were changed: a file is not what it was.",
                Hover(Block(v => v[0].Marks.Add(WitnessLog.Mark(WitnessLog.WordChanged)), shared: false)));
        }

        [Theory]
        [InlineData(Bogdan, Bogdan, "your")]
        [InlineData(Bogdan, Carol, "Bogdan's")]
        [InlineData(Dan, Bogdan, "another player's")]
        public void WhoSawAnotherVersion_IsSaidWithWhoseItIs(string of, string ownId, string whose)
        {
            string text = Hover(Block(v => v[0].Disagreements.Add(Ana + " " + of + " 5"), ownId));
            Assert.EndsWith(" Saw another version of " + whose + " share 5 than you.", text);
        }

        [Fact]
        public void ANewerParsek_IsSaid_WhetherItsShareWasReadOrNot()
        {
            string says = Start + SpaceRaceText.NewerParsek;
            Assert.Equal(says, Hover(Block(v => v[0].Outcome = RivalStandingOutcome.NewerFormat)));
            Assert.Equal(says, Hover(Block(v => v[0].Shared.FormatClass = RaceFormatClass.Newer)));
        }

        [Fact]
        public void MissingParts_AreNamedAsFarAsTheLineHoldsThem()
        {
            RacePlayerBlock player = Block();
            player.Notes.MissingParts = new[] { "tank.a", "tank.b" };
            Assert.Equal(Start + " Parts you do not have: tank.a, tank.b.", Hover(player));
            player.Notes.MissingParts = Enumerable.Range(10, 40).Select(i => "tank" + i).ToArray();
            Assert.Contains("tank19 +30.", Hover(player));
            player.Notes.MissingParts = new[] { new string('x', 5000) };
            Assert.EndsWith(" Parts you do not have: 1.", Hover(player));
        }

        [Fact]
        public void EverythingAtOnce_StaysWithinTheLine_AndTheFilesComeFirst()
        {
            RacePlayerBlock player = Block(v =>
            {
                v[0].Marks.Add(WitnessLog.Mark(WitnessLog.WordTwoVersions));
                v[0].Disagreements.Add(Ana + " " + Dan + " 5");
                v[0].Outcome = RivalStandingOutcome.NewerFormat;
            });
            player.Notes.MissingParts = new[] { new string('x', 5000) };
            player.Disclosure.Settings.AddRange(RaceDifficulty.Keys);
            Assert.StartsWith(Start + " Files in Ana's folder were changed", Hover(player));
        }
    }
}
