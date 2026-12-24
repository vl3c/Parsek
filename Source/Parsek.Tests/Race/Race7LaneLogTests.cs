using System;
using System.IO;
using System.Text.RegularExpressions;
using Parsek.TestCommands;
using Xunit;

namespace Parsek.Tests.Race
{
    /// <summary>
    /// The lane RACE-7-holder-change-folder-update (multiplayer T-32) before it flies: its steps over the
    /// committed folders <c>holder-gen1</c> and <c>holder-gen2</c>, and every pattern of it against what
    /// they wrote.
    /// </summary>
    [Collection("Sequential")]
    public class Race7LaneLogTests : RaceLanePlay
    {
        private const string Lane = "RACE-7-holder-change-folder-update";
        private const string Ada = "p_11111111111111111111111111111111", Bela = "p_22222222222222222222222222222222";
        private const string Taken = "Bela took Kerbin Orbit: day 1, 0:20:00 beats your day 1, 0:53:20";

        private string PlayLane()
        {
            PutShared("holder-gen1");
            Setup(StartOver(Ada, "fresh-career-ada"));
            Sync();
            ListHandles(ListHandlesKind.Board);
            Label("race7-before");
            PutShared("holder-gen2");
            SyncNow();
            ListHandles(ListHandlesKind.Board);
            Label("race7-taken");
            SyncNow();
            Label("race7-again");
            session.Sync.Stop();
            Assert.Equal(new[] { Taken }, messages);
            return string.Join("\n", log) + "\n";
        }

        /// <summary>Played once: each press waits out the verb's shortest time.</summary>
        private static string played;

        private string Played => played ?? (played = PlayLane());

        [Fact]
        public void EveryPattern_ReadsWhatTheGameWrites()
        {
            Assert.Empty(LanePatterns.Reds(Lane, Played));
            Assert.Equal(7, LanePatterns.Of(Lane, "required").Length);
        }

        /// <summary>What each kind of defect would write instead; every one turns the lane red.</summary>
        [Theory]
        [InlineData("another seat", "(StartOver: raceId=\\S+ playerId=)" + Ada, "$1" + Bela)]
        [InlineData("a new save takes the flight back", "ownSeq=1 ownFlights=1", "ownSeq=2 ownFlights=0")]
        [InlineData("a new save is not held back", ".*reason=withdrawal.*\n", "")]
        [InlineData("a file of the first share is missing", ",1,1,3/3", ",1,1,2/3")]
        [InlineData("Ada holds nothing before", "names='Ada' ut=3200", "names='' ut=none")]
        [InlineData("the newer share is not taken in", ",2,2,6/6", ",1,1,3/3")]
        [InlineData("a file of the newer share is missing", ",2,2,6/6", ",2,2,5/6")]
        [InlineData("the change is not logged", ".*Holder changed: .*\n", "")]
        [InlineData("the change is logged twice", "(.*Holder changed: .*\n)", "$1$1")]
        [InlineData("nobody is told", ".*Message posted: .*\n", "")]
        [InlineData("told twice", "(.*Message posted: .*\n)", "$1$1")]
        [InlineData("another date in the message", "0:20:00 beats", "0:20:01 beats")]
        [InlineData("the later date wins", "names='Bela' ut=1200", "names='Bela' ut=3200")]
        [InlineData("Ada keeps the point", "name='Ada' seq=1 points=0.00 held=0", "name='Ada' seq=1 points=1.00 held=1")]
        [InlineData("a mark on the row", "(ut=1200 points=1.00 marks=')'", "$1" + Bela + "@1200:unverified:not-covered'")]
        [InlineData("the button does nothing", ".*Sync now requested.*\n", "")]
        public void ADefect_TurnsTheLaneRed(string defect, string line, string instead)
        {
            string changed = Regex.Replace(Played, line, instead);
            Assert.True(changed != Played, defect + ": nothing to change");
            Assert.True(LanePatterns.Reds(Lane, changed).Count > 0, defect + " passes the lane");
        }

        /// <summary>
        /// Each forbidden pattern, against a line that is written when that happens, put before the mark where
        /// it would stand.
        /// </summary>
        [Fact]
        public void EveryForbiddenPattern_ReadsItsOwnLine()
        {
            string message = "RaceSync] " + string.Format(PostedLine, Taken);
            string changed = "RaceBoard] Holder changed: milestone=ReachedSpace from=" + Bela + " to=none ut=none";
            LanePatterns.EveryForbiddenIsRead(Lane, Played, new[]
            {
                new[] { "Parsek][ERROR][RaceSync] x", "race7-before" },
                new[] { "Parsek][INFO][" + changed, "race7-again" },
                new[] { "Parsek][INFO][" + message, "race7-again" },
                new[] { "Parsek][INFO][" + message, "race7-before" },
                new[] { "Parsek][INFO][RaceSync] " + string.Format(ExportedLine, 2), "race7-before" },
                new[] { "Parsek][INFO][RaceSync] " + string.Format(MirrorLine, 2, 2, "ok", 1, 0, 0), "race7-before" },
                new[] { "Parsek][INFO][RaceSync] " + string.Format(OutcomeLine, Bela, RivalStandingOutcome.Refused, 2, 2), "race7-taken" },
                new[] { "Parsek][INFO][RaceSync] " + WithdrawnLine, "race7-taken" },
            });
        }

        private const string PostedLine = "Message posted: {0}", ExportedLine = "exported seq={0} flights=";
        private const string MirrorLine = "own mirror: standings={0} latest={1} chain={2} gaps={3} ignored={4} refused={5}";
        private const string OutcomeLine = "rival: player={0} outcome={1} seq={2} flights={3}";
        private const string WithdrawnLine = "rival's standing withdrawn: player=";

        /// <summary>The words of the lines that are typed here, in the source of what writes them.</summary>
        [Theory]
        [InlineData("RaceSyncDriver.cs", "Message posted: ")]
        [InlineData("RaceSync.Export.cs", "exported seq={0} flights=")]
        [InlineData("RaceSyncDriver.cs", MirrorLine)]
        [InlineData("RivalImport.Outcome.cs", OutcomeLine)]
        [InlineData("RivalImport.Witness.cs", WithdrawnLine)]
        public void TheTypedLines_AreInTheSource(string file, string line)
        {
            LanePatterns.IsInTheSource(file, line);
        }

        /// <summary>
        /// The lane presses "Sync now" because the wait alone does not look again: the rival's newer share would
        /// be on the board up to a minute later.
        /// </summary>
        [Fact]
        public void WithoutTheButton_TheWaitEndsBeforeTheNewShareIsSeen()
        {
            PutShared("holder-gen1");
            Setup(StartOver(Ada, "fresh-career-ada"));
            Sync();
            PutShared("holder-gen2");
            Sync(afterADoing: true);
            session.Sync.Stop();
            Assert.Empty(messages);
            Assert.DoesNotContain(log, l => l.Contains("Holder changed: "));
        }
    }
}
