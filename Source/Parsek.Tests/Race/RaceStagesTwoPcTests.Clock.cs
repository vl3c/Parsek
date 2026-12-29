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
            Assert.Equal(flies, latest.LastByClock.HasValue);
            Assert.Equal(End, latest.Counts.At);
            if (!flies)
                Assert.Equal(before, ResultsOn(Bogdan));

            Plays(Bogdan, 23, TimeSpan.Zero, Flyby);
            Assert.Null(LatestOf(Bogdan).LastByClock);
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

        /// <summary>KSP stayed open while Ana played and Bogdan's clock went back: what was read before that is no answer.</summary>
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void ASlowClock_WaitsForALook_AlsoInAGameThatStayedOpen(bool loads)
        {
            Reaches(Ana, Landing, 20);
            Reaches(Bogdan, Orbit, 5);
            AllSync();
            Plays(Bogdan, 12, TimeSpan.Zero);
            Plays(Ana, 13, TimeSpan.Zero);
            int shares = LatestOf(Bogdan).Seq;
            pcs[Bogdan].Clock.SetUtc(Start.AddDays(20) - Month);
            if (loads)
                LoadsAgain(Bogdan);
            Syncs(Bogdan);
            Assert.Equal(shares, LatestOf(Bogdan).Seq);
            Reaches(Bogdan, Minmus, 30);
            Syncs(Bogdan);
            Assert.Equal(1, FlightsAtTheEnd(Bogdan));
            Assert.Equal(shares + 1, LatestOf(Bogdan).Seq);
        }

        /// <summary>One PC that ran fast for an evening is set right as before: no rival says that date.</summary>
        [Fact]
        public void AFastEvening_CostsNothing_WhenTheRivalsWereRight()
        {
            Plays(Bogdan, 2, TimeSpan.Zero, Orbit);
            Plays(Ana, 3, Month, Landing);
            Plays(Bogdan, 4, TimeSpan.Zero);
            Plays(Ana, 5, TimeSpan.Zero, Flyby);
            Assert.Null(LatestOf(Ana).LastByClock);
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
            Assert.NotNull(LatestOf(Ana).LastByClock);
            Plays(Bogdan, 4, TimeSpan.Zero);
            Assert.Null(LatestOf(Bogdan).LastByClock);
            Plays(Ana, 5, TimeSpan.Zero);
            Assert.Null(LatestOf(Ana).LastByClock);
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

        /// <summary>
        /// Bogdan ran fast past the end for an evening and does not play again before it. Ana's clock was slow for an evening, or a few hours
        /// fast. What she flies with a right clock after that counts.
        /// </summary>
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void AWrongEvening_CostsNoMoreThanThat_WhenARivalRanFast(bool isFast)
        {
            Plays(Bogdan, 2, Month, Orbit);
            Plays(Ana, 5, TimeSpan.FromHours(isFast ? 3 : 0), Orbit);
            if (isFast)
                Plays(Ana, 5.05, TimeSpan.Zero, Flyby);
            else
                Plays(Ana, 6, TimeSpan.FromDays(-5), Flyby);
            Assert.NotNull(LatestOf(Ana).LastByClock);
            Plays(Ana, 7, TimeSpan.Zero, Landing);
            Assert.Null(LatestOf(Ana).LastByClock);
            Plays(Ana, 8, TimeSpan.Zero, Minmus);
            Assert.Equal(4, FlightsAtTheEnd(Ana));
            AllAt(End.AddDays(1));
            AllSync();
            AssertAllAgree();
        }

        /// <summary>A rival's clock that is off by hours is no proof while it shows a time before the end.</summary>
        [Fact]
        public void ARivalAFewHoursAhead_IsNoSign_BeforeTheEnd()
        {
            Plays(Ana, 8, Month, Orbit);
            Plays(Bogdan, 9.8, TimeSpan.FromHours(2), Orbit);
            Plays(Ana, 9.85, TimeSpan.Zero, Flyby);
            Assert.Equal(2, FlightsAtTheEnd(Ana));
        }

        /// <summary>
        /// "No retakes": Ana lands while her share waits for the shared folder, and Bogdan lands later, on a later date. Her landing
        /// was flown without knowing of his, although the look comes before her share goes out.
        /// </summary>
        [Fact]
        public void WhatWaitedForTheLook_WasFlownWithoutItsNews()
        {
            foreach (RaceSimMachine pc in pcs.Values)
                pc.Race.NoRetakes = true;
            Plays(Bogdan, 1, TimeSpan.Zero, Orbit);
            Plays(Ana, 2, TimeSpan.FromDays(6), Orbit);
            int seen = LatestOf(Ana).Seen[pcs[Bogdan].PlayerId];
            pcs[Ana].FolderIsAway = true;
            pcs[Ana].Clock.SetUtc(Start.AddDays(3));
            LoadsAgain(Ana);
            Reaches(Ana, Landing, 6);
            Syncs(Ana);
            Assert.Equal(seen, LatestOf(Ana).Seen[pcs[Bogdan].PlayerId]);
            Plays(Bogdan, 4, TimeSpan.Zero);
            Reaches(Bogdan, Landing, 7);
            Syncs(Bogdan);
            pcs[Ana].FolderIsAway = false;
            Plays(Ana, 5, TimeSpan.Zero);
            Assert.Equal(2, LatestOf(Ana).Recordings.Count);
            Assert.True(LatestOf(Ana).Seen[pcs[Bogdan].PlayerId] < LatestOf(Bogdan).Seq);
            // What comes after it was flown with the news.
            Plays(Ana, 6, TimeSpan.Zero, Minmus);
            Assert.Equal(LatestOf(Bogdan).Seq, LatestOf(Ana).Seen[pcs[Bogdan].PlayerId]);
            AllSync();
            RaceBoard board = pcs[Bogdan].Driver.Board;
            Assert.Equal(Ana, board.Players[board.Rows.Single(r => r.LadderRow.Id == Landing).Holders.Single()].DisplayName);
            AllAt(End.AddDays(1));
            AllSync();
            Assert.Equal("1:Ana", WinnersOn(Bogdan));
            AssertAllAgree();
        }
    }
}
