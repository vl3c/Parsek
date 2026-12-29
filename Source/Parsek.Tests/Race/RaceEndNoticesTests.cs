using System;
using System.Collections.Generic;
using Parsek.Tests.Generators;
using Parsek.Tests.Race.Sim;
using Xunit;
using static Parsek.Tests.Generators.InMemoryRaceFolder;

namespace Parsek.Tests.Race
{
    /// <summary>One message an hour before the end of a game and one when it passes (<see cref="RaceEndNotices"/>; design 7.10).</summary>
    [Collection("Sequential")]
    public class RaceEndNoticesTests : IDisposable
    {
        private static readonly DateTime End = new DateTime(2026, 12, 30, 19, 0, 0, DateTimeKind.Utc);
        private const string Passed = "Time is up: the end date of this game has passed. The next sync shows the result";
        private RaceEndNotices notices = new RaceEndNotices();

        private static string Soon(string left, DateTime end)
        {
            return "This game ends in " + left + ", at " + end.ToLocalTime().ToString("HH:mm") + ". Only what you have finished by then counts";
        }

        private string At(double secondsToEnd, bool inFlight = true, DateTime? end = null)
        {
            return notices.Look(end ?? End, End.AddSeconds(-secondsToEnd), inFlight);
        }

        [Fact]
        public void EachIsSaidOnce_AtItsRealTime()
        {
            Assert.Null(At(3601));
            Assert.False(notices.IsUnsaved);
            Assert.Equal(Soon("1 hour", End), At(3600));
            Assert.True(notices.IsUnsaved);
            Assert.Null(At(3599));
            Assert.Null(At(1));
            Assert.Equal(Passed, At(0));
            Assert.Null(At(-1));
            Assert.Null(At(-500));
            Assert.Equal("2026-12-30T19:00:00Z", notices.SoonOf);
            Assert.Equal(notices.SoonOf, notices.PassedOf);
        }

        [Theory]
        [InlineData(1500, "25 minutes")]
        [InlineData(3569, "59 minutes")]
        [InlineData(80, "1 minute")]
        [InlineData(5, "1 minute")]
        public void AGameOpenedInTheLastHour_SaysTheTimeThatIsLeft(double seconds, string left)
        {
            Assert.Equal(Soon(left, End), At(seconds));
        }

        [Fact]
        public void AGameOpenedAfterTheEnd_SaysNeither()
        {
            Assert.Null(At(-5));
            Assert.Null(At(-5000, false));
            Assert.False(notices.IsUnsaved);
        }

        [Fact]
        public void WhatWasSaidBefore_IsNotSaidAgain_AndAnotherEndHasItsOwnTwo()
        {
            notices = new RaceEndNotices { SoonOf = "2026-12-30T19:00:00Z" };
            Assert.Null(At(600));
            Assert.Equal(Passed, At(-1));
            // Put off by a day, before or after it passed.
            DateTime later = End.AddDays(1);
            Assert.Null(At(-10, end: later));
            Assert.Equal(Soon("30 minutes", later), notices.Look(later, later.AddMinutes(-30), true));
            Assert.Equal(Passed, notices.Look(later, later, true));
        }

        [Fact]
        public void AClockSetBackAfterTheEnd_SaysNothingTwice()
        {
            At(1);
            Assert.Equal(Passed, At(-1));
            Assert.Null(At(1800));
            Assert.Null(At(-2));
        }

        [Fact]
        public void OutsideAFlight_TheResultIsTheSecondMessage()
        {
            At(10, false);
            Assert.Null(At(0, false));
            Assert.Null(At(-40, false));
            notices.NoteResult(End);
            Assert.Null(At(-41, false));
            Assert.Null(At(-500));
            Assert.Equal("2026-12-30T19:00:00Z", notices.PassedOf);
        }

        [Fact]
        public void WithNoResultInTime_ItIsSaidAfterAll()
        {
            At(10, false);
            Assert.Null(At(0, false));
            Assert.Null(At(-89, false));
            Assert.Equal(Passed, At(-90, false));
        }

        [Fact]
        public void AFlightThatBeginsMeanwhile_DoesNotWaitForTheResult()
        {
            At(10, false);
            Assert.Null(At(0, false));
            Assert.Equal(Passed, At(-20));
        }

        [Fact]
        public void AGameWithoutAnEnd_SaysNothing()
        {
            Assert.Null(notices.Look(null, End, true));
            Assert.Null(RaceEndNotices.CurrentEnd(null, null));
            Assert.Equal(End, RaceEndNotices.CurrentEnd(new RaceManifest { EndRealTime = End }, null));
        }

        // catches: the dialog before the result is known, twice for one end, and not at the next one.
        [Fact]
        public void WhatNext_IsAskedOnceForEachEnd_WhenTheResultIsKnown()
        {
            DateTime second = End.AddDays(30);
            Assert.False(notices.IsAskDue(null));
            Assert.False(notices.IsAskDue(End));
            notices.NoteResult(End);
            Assert.True(notices.IsAskDue(End));
            Assert.False(notices.IsAskDue(second));
            notices.NoteAsked(End);
            Assert.False(notices.IsAskDue(End));
            Assert.True(notices.IsUnsaved);
            notices.NoteResult(second);
            Assert.True(notices.IsAskDue(second));
        }

        // ------------------------------------------------------------------ in the game

        private readonly List<string> log = new List<string>();
        private readonly List<string> shown = new List<string>();

        public RaceEndNoticesTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = log.Add;
            ParsekLog.ScreenMessageSinkForTesting = (text, seconds) => shown.Add(text);
            RaceGate.Clear(out _);
            RaceFreeze.ResetForTesting();
            RaceClock.AheadForTesting = TimeSpan.Zero;
        }

        public void Dispose()
        {
            RaceClock.AheadForTesting = TimeSpan.Zero;
            RaceFreeze.ResetForTesting();
            ParsekLog.ResetTestOverrides();
        }

        private static RaceSession Scene(InMemoryRaceFolder own, SyncMemory memory, bool inFlight)
        {
            RaceSession session = RaceSession.Open(RaceSessionTests.Link(), own);
            session.StartSync(new FakePublicState(memory.Files), null, memory, null, default(StandingGame), inFlight, false, null);
            return session;
        }

        // catches: a message at every scene or load, a note that drops what else local.cfg holds, and one that is lost with the visit.
        [Fact]
        public void BothAreSaidInAFlight_AndLocalCfgKeepsIt()
        {
            ConfigNode race = RaceCfg();
            race.SetValue("endRealTime", RaceTimestamp.Format(DateTime.UtcNow.AddMinutes(30)), true);
            InMemoryRaceFolder own = new InMemoryRaceFolder().With("local.cfg", LocalCfg()).With("race.cfg", race);
            var memory = new SyncMemory();
            RaceSession flight = Scene(own, memory, true);
            flight.Sync.Step();
            Assert.Single(shown);
            Assert.StartsWith("This game ends in 30 minutes, at ", shown[0]);
            Assert.Contains(log, l => l.Contains("[INFO][RaceSync] Message posted: This game ends in 30 minutes"));
            string soon = RaceSession.Open(RaceSessionTests.Link(), own).Local.EndSoonTold;
            Assert.Equal(race.GetValue("endRealTime"), soon);

            // The next scene, and the save opened anew.
            Scene(own, memory, false).Sync.Step();
            memory = new SyncMemory();
            flight = Scene(own, memory, true);
            flight.Sync.Step();
            Assert.Single(shown);

            RaceClock.AheadForTesting = TimeSpan.FromMinutes(31);
            flight.Sync.Step();
            Assert.Equal(2, shown.Count);
            Assert.Equal(Passed, shown[1]);
            RaceLocal local = RaceSession.Open(RaceSessionTests.Link(), own).Local;
            Assert.Equal(soon, local.EndPassedTold);
            Assert.Equal("Vera", local.DisplayName);
            RaceClock.AheadForTesting = TimeSpan.FromMinutes(32);
            flight.Sync.Step();
            Scene(own, new SyncMemory(), true).Sync.Step();
            Assert.Equal(2, shown.Count);
        }

        private static ConfigNode EndsIn(double minutes)
        {
            ConfigNode race = RaceCfg();
            race.SetValue("endRealTime", RaceTimestamp.Format(DateTime.UtcNow.AddMinutes(minutes)), true);
            return race;
        }

        // catches: "Time is up" after the winner was named already.
        [Fact]
        public void AtTheSpaceCenter_TheResultTakesThePlaceOfTheSecond()
        {
            InMemoryRaceFolder own = new InMemoryRaceFolder().With("local.cfg", LocalCfg()).With("race.cfg", EndsIn(30));
            RaceSession center = Scene(own, new SyncMemory(), false);
            center.Sync.Step();
            Assert.Single(shown);
            foreach (double minutes in new[] { 30.5, 32.0, 40.0 })
            {
                RaceClock.AheadForTesting = TimeSpan.FromMinutes(minutes);
                for (int i = 0; i < 5; i++)
                    center.Sync.Step();
                Assert.True(shown.Count == 2 && !shown.Contains(Passed), string.Join("\n", shown));
            }
            Assert.NotNull(RaceSession.Open(RaceSessionTests.Link(), own).Local.EndPassedTold);
        }

        // catches: a note written while the save folder is put back, and one that is forgotten because of it.
        [Fact]
        public void WhileNoRaceFileMayBeWritten_ItIsSaid_AndNotedLater()
        {
            InMemoryRaceFolder own = new InMemoryRaceFolder().With("local.cfg", LocalCfg()).With("race.cfg", EndsIn(30));
            RaceSession session = Scene(own, new SyncMemory(), true);
            bool frozen = true;
            RaceFreeze.Install(() => frozen);
            session.Sync.Step();
            Assert.Single(shown);
            Assert.Null(RaceSession.Open(RaceSessionTests.Link(), own).Local.EndSoonTold);
            frozen = false;
            RaceClock.AheadForTesting = TimeSpan.FromSeconds(5);
            session.Sync.Step();
            Assert.Single(shown);
            Assert.NotNull(RaceSession.Open(RaceSessionTests.Link(), own).Local.EndSoonTold);
        }
    }
}
