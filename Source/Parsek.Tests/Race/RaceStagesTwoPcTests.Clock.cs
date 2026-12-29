using System;
using System.Collections.Generic;
using System.Linq;
using Parsek.Tests.Race.Sim;
using Xunit;

namespace Parsek.Tests.Race
{
    // A PC clock that is wrong around the end of the game (design 7.10, "A clock set back", cases 20 and 20a).
    public partial class RaceStagesTwoPcTests
    {
        private static readonly TimeSpan Month = TimeSpan.FromDays(31);

        /// <summary>The player syncs on a day by the right clock, with theirs off by so much; first the PC looks, then they fly.</summary>
        private void Plays(string name, double day, TimeSpan off, string milestone = null)
        {
            pcs[name].Clock.SetUtc(Start.AddDays(day) + off);
            LoadsAgain(name);
            Syncs(name);
            if (milestone == null)
                return;
            Reaches(name, milestone, 3 + day);
            Syncs(name);
        }

        private int FlightsAtTheEnd(string name)
        {
            return OwnMirror.Scan(pcs[name].Files, pcs[name].PlayerId).Stamps.Where(s => s.Value < End).Select(s => s.Key).DefaultIfEmpty(0).Max() is int seq && seq > 0
                ? ReadOwn(name, seq).Recordings.Count : 0;
        }

        private Standing ReadOwn(string name, int seq)
        {
            byte[] bytes;
            Standing standing;
            Assert.True(pcs[name].Files.TryRead(RacePaths.OwnStanding(seq), 1 << 20, out bytes, out _));
            Assert.True(StandingCodec.TryRead(bytes, out standing, out _));
            return standing;
        }

        /// <summary>Both had synced after the end, and then Bogdan's clock went back by a month.</summary>
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void AClockSetBackAfterTheEnd_ChangesNoResult(bool flies)
        {
            FirstStageIsOver();
            string before = ResultsOn(Ana);
            int shares = LatestOf(Bogdan).Seq;
            Plays(Bogdan, 21, -Month, flies ? Landing : null);
            Assert.Equal(1, FlightsAtTheEnd(Bogdan));
            Plays(Bogdan, 22, -Month, flies ? Minmus : null);
            Assert.Equal(1, FlightsAtTheEnd(Bogdan));
            Standing latest = LatestOf(Bogdan);
            Assert.Equal(flies ? shares + 2 : shares, latest.Seq);
            Assert.Equal(flies, latest.ClockSlow);
            Assert.Equal(End, latest.Counts.At);
            if (!flies)
                Assert.Equal(before, ResultsOn(Bogdan));

            Plays(Bogdan, 23, TimeSpan.Zero, Flyby);
            Assert.False(LatestOf(Bogdan).ClockSlow);
            Assert.Equal(Start.AddDays(23).Date, LatestOf(Bogdan).ExportedRealTime.Date);
            AllSync();
            Assert.Equal("1:Ana", WinnersOn(Ana));
            AssertAllAgree();
        }

        /// <summary>
        /// What Bogdan's game knew of Ana was from before the end when it was loaded, and even a flight that is there
        /// already waits until her newest share was read.
        /// </summary>
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void ASlowClock_SharesNothing_BeforeTheRivalsDatesAreIn(bool flies)
        {
            Reaches(Ana, Landing, 20);
            Reaches(Bogdan, Orbit, 5);
            AllSync();
            Plays(Bogdan, 12, TimeSpan.Zero);
            Plays(Ana, 13, TimeSpan.Zero);
            int shares = LatestOf(Bogdan).Seq;

            // The shared folder is away: Ana's news cannot be read.
            store.SetOnline(Bogdan, false);
            pcs[Bogdan].Clock.SetUtc(Start.AddDays(20) - Month);
            LoadsAgain(Bogdan);
            if (flies)
                Reaches(Bogdan, Minmus, 30);
            Syncs(Bogdan);
            Assert.Equal(1, FlightsAtTheEnd(Bogdan));
            store.SetOnline(Bogdan, true);
            store.RunUntilQuiet();
            Plays(Bogdan, 20.5, -Month);
            Assert.Equal(1, FlightsAtTheEnd(Bogdan));
            Assert.Equal(flies ? shares + 1 : shares, LatestOf(Bogdan).Seq);
            AllAt(Start.AddDays(21));
            AllSync();
            Assert.Equal("1:Ana", WinnersOn(Bogdan));
            AssertAllAgree();
        }

        /// <summary>One PC that ran fast for an evening is set right as before: no rival says that date.</summary>
        [Fact]
        public void AFastEvening_CostsNothing_WhenTheRivalsWereRight()
        {
            Plays(Bogdan, 2, TimeSpan.Zero, Orbit);
            Plays(Ana, 3, Month, Landing);
            Plays(Bogdan, 4, TimeSpan.Zero);
            Plays(Ana, 5, TimeSpan.Zero, Flyby);
            Assert.False(LatestOf(Ana).ClockSlow);
            Assert.Equal(2, FlightsAtTheEnd(Ana));
            AllAt(End.AddDays(1));
            AllSync();
            Assert.Equal("1:Ana", WinnersOn(Bogdan));
            AssertAllAgree();
        }

        /// <summary>Both ran fast past the end for one evening. Once both were here with a right clock, nothing of it is left.</summary>
        [Fact]
        public void TwoFastEvenings_AreForgotten_OnceBothWereHereAgain()
        {
            Plays(Ana, 2, Month, Landing);
            Plays(Bogdan, 2.1, Month - TimeSpan.FromDays(1), Orbit);
            Plays(Ana, 3, TimeSpan.Zero, Flyby);
            Assert.True(LatestOf(Ana).ClockSlow);
            Plays(Bogdan, 4, TimeSpan.Zero);
            Assert.False(LatestOf(Bogdan).ClockSlow);
            Plays(Ana, 5, TimeSpan.Zero);
            Assert.False(LatestOf(Ana).ClockSlow);
            Assert.Equal(2, FlightsAtTheEnd(Ana));
            Assert.Empty(pcs[Ana].Driver.Finals);
            AllAt(End.AddDays(1));
            AllSync();
            Assert.Equal("1:Ana", WinnersOn(Bogdan));
            AssertAllAgree();
        }

        /// <summary>A slow clock still offers the next stage, and its end is as far away as it should be.</summary>
        [Fact]
        public void ASlowClock_CanStartTheNextStage()
        {
            FirstStageIsOver();
            Plays(Ana, 20, TimeSpan.Zero, Flyby);
            Plays(Bogdan, 21, -Month);
            Assert.True(pcs[Bogdan].Driver.CanChoose);
            Assert.False(pcs[Bogdan].Driver.Choose(Start.AddDays(22)));
            Assert.True(pcs[Bogdan].Driver.Choose(Start.AddDays(60)));
            Syncs(Bogdan);
            pcs[Ana].Clock.SetUtc(Start.AddDays(22));
            Accepts(Ana, Bogdan, Start.AddDays(60));
            Syncs(Bogdan);
            Assert.Equal(Start.AddDays(60), pcs[Bogdan].Driver.CurrentEnd);
            Assert.Equal("1:Ana", WinnersOn(Bogdan));
        }
    }
}
