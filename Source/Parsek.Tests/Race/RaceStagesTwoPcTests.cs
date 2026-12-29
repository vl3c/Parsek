using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Parsek.Tests.Generators;
using Parsek.Tests.Race.Sim;
using Xunit;

namespace Parsek.Tests.Race
{
    /// <summary>
    /// A game that goes on after its end (multiplayer R7-16; design 7.10 "Stages", cases 19a to 19f), played by the real
    /// exchange on one PC for each player over a synced folder in memory.
    /// </summary>
    [Collection("Sequential")]
    public partial class RaceStagesTwoPcTests : IDisposable
    {
        private const string Ana = "Ana", Bogdan = "Bogdan", Carol = "Carol", Late = "Dan";
        private const string Orbit = "Kerbin/Orbit", Flyby = "Mun/Flyby", Landing = "Mun/Landing", Minmus = "Minmus/Landing", Duna = "Duna/Orbit";
        private static readonly DateTime Start = new DateTime(2027, 1, 1, 18, 0, 0, DateTimeKind.Utc);
        private static readonly DateTime End = Start.AddDays(10);

        private readonly SimSchedule schedule = SimSchedule.FromSeed(716);
        private readonly FakeSyncedStore store;
        private readonly SortedDictionary<string, RaceSimMachine> pcs = new SortedDictionary<string, RaceSimMachine>(StringComparer.Ordinal);
        private readonly List<string> said = new List<string>();
        private readonly List<string> log = new List<string>();

        public RaceStagesTwoPcTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => log.Add(line);
            ParsekLog.ScreenMessageSinkForTesting = (text, seconds) => said.Add(text);
            RaceGate.Clear(out _);
            RaceFreeze.ResetForTesting();
            store = new FakeSyncedStore(schedule);
            store.AddMachine("creator");
            store.Write("creator", "race.cfg", System.Text.Encoding.UTF8.GetBytes(InMemoryRaceFolder.CfgText(InMemoryRaceFolder.RaceCfg())));
            Joins(Ana, '1');
            Joins(Bogdan, '2');
        }

        public void Dispose()
        {
            RaceFreeze.ResetForTesting();
            RaceGate.Clear(out _);
            SettledSceneNotices.Clear();
            ParsekLog.ResetTestOverrides();
        }

        private RaceSimMachine Joins(string name, char digit)
        {
            store.AddMachine(name);
            // It gets what is in the folder already.
            store.SetOnline(name, false);
            store.SetOnline(name, true);
            store.RunUntilQuiet();
            var pc = new RaceSimMachine(store, name, InMemoryRaceFolder.PlayerId(digit), pcs.Count > 0 ? pcs[Ana].Clock.UtcNow : Start);
            pc.Race.EndRealTime = End;
            pc.Join();
            return pcs[name] = pc;
        }

        private void Reaches(string name, string milestone, double day)
        {
            RaceSimMachine pc = pcs[name];
            string id = name + pc.Flights.Count.ToString(CultureInfo.InvariantCulture);
            pc.Flights.Add(new FakePublicState.Flight { Id = id, Tree = "t-" + id, EndUT = BoardFixture.Day(400) });
            pc.Milestones.Add(new PublicMilestone { MilestoneId = milestone, UT = BoardFixture.Day(1) * day, RecordingId = id });
        }

        /// <summary>The player is at the Space Center until nothing is left to do, and stays there.</summary>
        private RaceSimMachine Syncs(string name, Action<RaceSyncDriver> does = null)
        {
            RaceSimMachine pc = pcs[name];
            pc.LeaveScene();
            store.RunUntilQuiet();
            // More than one: what is read in the first can ask for more.
            for (int visit = 0; visit < 3; visit++)
            {
                pc.LeaveScene();
                pc.Clock.AdvanceReal(TimeSpan.FromMinutes(5));
                pc.EnterScene();
                Runs(pc);
                store.RunUntilQuiet();
            }
            if (does != null)
            {
                does(pc.Driver);
                Runs(pc);
                store.RunUntilQuiet();
            }
            return pc;
        }

        private static void Runs(RaceSimMachine pc)
        {
            for (int frame = 0; pc.Frame(); frame++)
                Assert.True(frame < 5000, "it does not end");
        }

        private void AllSync(params string[] names)
        {
            for (int round = 0; round < 2; round++)
            {
                foreach (string name in names.Length > 0 ? names : pcs.Keys.ToArray())
                    Syncs(name);
            }
        }

        private void AllAt(DateTime now)
        {
            foreach (RaceSimMachine pc in pcs.Values)
                pc.Clock.SetUtc(now);
        }

        private void Chooses(string name, DateTime to)
        {
            Syncs(name, driver => Assert.True(driver.Choose(to), name + " cannot choose; waits for " + string.Join(",", driver.WaitsFor)));
        }

        /// <summary>One proposes the end, and the other accepts it.</summary>
        private void StartStage(string first, string second, DateTime to)
        {
            Chooses(first, to);
            Accepts(second, first, to);
        }

        private void Accepts(string name, string from, DateTime to)
        {
            Syncs(name, driver =>
            {
                Assert.Equal(from, NameOf(driver.Offered.By));
                Assert.Equal(to, driver.Offered.To);
                Assert.True(driver.Choose(driver.Offered.To));
            });
            Assert.Equal(to, pcs[name].Driver.CurrentEnd);
        }

        private int Said(string begin)
        {
            return said.Count(s => s.StartsWith(begin, StringComparison.Ordinal));
        }

        private Standing LatestOf(string name)
        {
            return OwnMirror.Scan(pcs[name].Files, pcs[name].PlayerId).Latest;
        }

        private string[] WaitsFor(string name)
        {
            return pcs[name].Driver.WaitsFor.Select(NameOf).ToArray();
        }

        private string NameOf(string id)
        {
            return pcs.Values.Single(p => p.PlayerId == id).Name;
        }

        /// <summary>"1:Ana 2:Bogdan": who won each stage that is over, on that PC.</summary>
        private string WinnersOn(string name)
        {
            return string.Join(" ", pcs[name].Driver.Finals.Select(f => f.Stage.ToString(CultureInfo.InvariantCulture) + ":"
                + string.Join("+", f.Winners.Select(w => f.Board.Players[w].DisplayName))));
        }

        private string ResultsOn(string name)
        {
            RaceSyncDriver driver = pcs[name].Driver;
            return SameFilesSameBoardPropertyTests.BoardOf(driver.Board, null) + "END " + RaceTimestamp.Format(driver.CurrentEnd.Value) + "\n"
                + string.Join("\n", driver.Finals.Select(f => f.Describe() + "\n" + SameFilesSameBoardPropertyTests.BoardOf(f.Board, null)));
        }

        /// <summary>Also a PC that sees the folder now for the first time.</summary>
        private void AssertAllAgree()
        {
            string expected = ResultsOn(Ana);
            foreach (string name in pcs.Keys)
                Assert.Equal(expected, ResultsOn(name));
            var newcomer = Joins(Late, '4');
            Syncs(Late);
            Syncs(Late);
            Assert.Equal(pcs[Ana].Driver.CurrentEnd, newcomer.Driver.CurrentEnd);
            Assert.Equal(pcs[Ana].Driver.Finals.Select(f => f.Describe()), newcomer.Driver.Finals.Select(f => f.Describe()));
            pcs.Remove(Late);
        }

        /// <summary>Ana wins the first stage; everybody has synced after its end.</summary>
        private void FirstStageIsOver()
        {
            Reaches(Ana, Orbit, 3);
            Reaches(Ana, Landing, 20);
            Reaches(Bogdan, Orbit, 5);
            AllSync();
            AllAt(End.AddDays(1));
            AllSync();
            Assert.Equal("1:Ana", WinnersOn(Ana));
            Assert.Empty(WaitsFor(Ana));
        }

        [Fact]
        public void TheSecondStage_IsWonByThePointsGainedInIt()
        {
            FirstStageIsOver();
            StartStage(Ana, Bogdan, End.AddDays(30));
            AllSync();
            Assert.Equal("1:Ana", WinnersOn(Bogdan));
            Assert.Empty(pcs[Bogdan].Driver.WaitsFor);
            // In her color.
            Assert.Single(said.Where(s => s.Contains(">Ana wants to play another stage, until ")));
            Assert.DoesNotContain(said, s => s.Contains("Bogdan wants to play"));
            Assert.Equal(2, Said("The next stage has started and ends on "));
            // Both knew the winner already.
            Assert.DoesNotContain(said, s => s.Contains(" won stage "));

            Reaches(Bogdan, Minmus, 40);
            AllSync();
            AllAt(End.AddDays(31));
            AllSync();
            foreach (string name in new[] { Ana, Bogdan })
                Assert.Equal("1:Ana 2:Bogdan", WinnersOn(name));
            RaceFinal second = pcs[Ana].Driver.Finals[1];
            Assert.Equal(new[] { Ana }, second.Leaders.Select(p => second.Board.Players[p].DisplayName));
            AssertAllAgree();
        }

        /// <summary>Case 19b.</summary>
        [Fact]
        public void WhatIsFlownBetweenTheEndAndTheExtension_CountsForTheNextStage()
        {
            FirstStageIsOver();
            Reaches(Bogdan, Duna, 60);
            AllSync();
            Assert.Equal("1:Ana", WinnersOn(Bogdan));
            StartStage(Bogdan, Ana, End.AddDays(30));
            AllAt(End.AddDays(31));
            AllSync();
            Assert.Equal("1:Ana 2:Bogdan", WinnersOn(Ana));
            AssertAllAgree();
        }

        /// <summary>
        /// Case 19c: Carol was away with flights from before the end. The others go on, and once Carol syncs the finished stage has
        /// another winner. What she got there is no gain of the next stage, nor of the one after it.
        /// </summary>
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void WhatWasFlownBeforeTheEnd_CountsThere_HoweverLateItComes(bool afterTheSecondStageToo)
        {
            Joins(Carol, '3');
            Reaches(Ana, Orbit, 3);
            AllSync();
            store.SetOnline(Carol, false);
            Reaches(Carol, Duna, 8);
            Reaches(Carol, Landing, 7);
            Syncs(Carol);
            AllAt(End.AddDays(1));
            AllSync(Ana, Bogdan);
            Assert.Equal(new[] { Carol }, WaitsFor(Ana));
            Assert.Equal("1:Ana", WinnersOn(Ana));
            Assert.Equal(1, Said("The game has ended: so far Ana leads"));
            Assert.Equal(1, Said("The game has ended: so far you lead"));
            StartStage(Ana, Bogdan, End.AddDays(20));
            AllSync(Ana, Bogdan);
            Assert.Equal(1, Said("Ana won stage 1"));
            Assert.Equal(1, Said("You won stage 1"));
            Reaches(Bogdan, Minmus, 40);
            AllSync(Ana, Bogdan);
            if (afterTheSecondStageToo)
            {
                AllAt(End.AddDays(21));
                AllSync(Ana, Bogdan);
                // Carol was not in the second stage, as far as they know.
                Assert.Empty(WaitsFor(Ana));
                StartStage(Bogdan, Ana, End.AddDays(50));
                AllSync(Ana, Bogdan);
                Assert.Equal("1:Ana 2:Bogdan", WinnersOn(Ana));
            }

            store.SetOnline(Carol, true);
            AllSync();
            AllSync();
            foreach (string name in pcs.Keys)
                Assert.StartsWith("1:Carol", WinnersOn(name));
            Assert.True(said.Count(l => l == "A late share changed stage 1: Carol wins it now") == 2, string.Join("\n", said));
            Assert.Equal(2, Said("You won stage 1"));
            Assert.Equal(2, Said("A late share changed"));
            AllAt(End.AddDays(51));
            AllSync();
            foreach (string name in pcs.Keys)
                Assert.Equal(afterTheSecondStageToo ? "1:Carol 2:Bogdan 3:" : "1:Carol 2:Bogdan", WinnersOn(name));
            for (int stage = 1; stage < pcs[Ana].Driver.Finals.Count; stage++)
            {
                RaceFinal final = pcs[Ana].Driver.Finals[stage];
                int carol = final.Board.Players.Select(p => p.DisplayName).ToList().IndexOf(Carol);
                Assert.True(carol >= 0);
                Assert.True(final.Gained[carol].IsNone);
            }
            AssertAllAgree();
        }

        /// <summary>Who chose the stage is in it, and waited for at its end, also when nothing was heard of them since.</summary>
        [Fact]
        public void WhoChoseAStage_IsWaitedForAtItsEnd()
        {
            FirstStageIsOver();
            Chooses(Ana, End.AddDays(30));
            Accepts(Bogdan, Ana, End.AddDays(30));
            AllAt(End.AddDays(31));
            Syncs(Bogdan);
            Syncs(Bogdan);
            Assert.Equal(new[] { Ana }, WaitsFor(Bogdan));
            AllSync();
            Assert.Empty(WaitsFor(Bogdan));
        }

        /// <summary>Nothing went on yet: then a late share changes the final board, and the winner is final with the last one.</summary>
        [Fact]
        public void TheWinner_IsFinal_OnceEverybodyHasSynced()
        {
            Reaches(Ana, Orbit, 3);
            AllSync();
            AllAt(End.AddDays(1));
            Syncs(Ana);
            Syncs(Ana);
            Assert.Equal(1, Said("The game has ended: so far you lead"));
            Assert.Equal(0, Said("Everybody has synced"));
            Syncs(Bogdan);
            Assert.Equal(1, Said("The game has ended: Ana wins"));
            Syncs(Ana);
            Syncs(Ana);
            Assert.Equal(1, Said("Everybody has synced: you win"));
        }

        /// <summary>Cases 19g and 19h.</summary>
        [Fact]
        public void OnePlayerAlone_StartsNothing_AndAChoiceCanBeTakenBack()
        {
            FirstStageIsOver();
            RaceSyncDriver ana = pcs[Ana].Driver;
            Assert.True(ana.CanChoose);
            Assert.False(ana.Choose(End.AddDays(7)), "less than 7 days ahead");
            Assert.False(ana.Choose(End.AddDays(200)), "more than half a year ahead");
            Chooses(Ana, End.AddDays(20));
            AllSync();
            Assert.Equal(End.AddDays(20), pcs[Ana].Driver.OwnChoice);
            Assert.Equal(End, pcs[Bogdan].Driver.CurrentEnd);
            Syncs(Ana, driver => Assert.True(driver.Choose(null)));
            AllSync();
            Assert.Null(pcs[Ana].Driver.OwnChoice);
            Assert.Null(pcs[Bogdan].Driver.Offered);

            Chooses(Ana, End.AddDays(20));
            AllAt(End.AddDays(15));
            Syncs(Bogdan, driver =>
            {
                Assert.Null(driver.Offered.To);
                Assert.True(driver.Choose(End.AddDays(40)));
            });
            Assert.Equal(End.AddDays(40), pcs[Bogdan].Driver.CurrentEnd);
            AllSync();
            Assert.Equal(End.AddDays(40), pcs[Ana].Driver.CurrentEnd);
        }

        /// <summary>Case 19d: they chose before they heard of each other.</summary>
        [Fact]
        public void TwoWhoChoseOnTheirOwn_StartAtTheNextSync_WithTheEarlierEnd()
        {
            FirstStageIsOver();
            store.SetOnline(Ana, false);
            Chooses(Ana, End.AddDays(40));
            Chooses(Bogdan, End.AddDays(20));
            store.SetOnline(Ana, true);
            AllSync();
            foreach (string name in pcs.Keys)
                Assert.Equal(End.AddDays(20), pcs[name].Driver.CurrentEnd);
            AssertAllAgree();
        }

        /// <summary>Case 19c: stopped before the end. The points stay.</summary>
        [Fact]
        public void WhoStopped_IsNotWaitedFor_UntilTheyPlayAgain()
        {
            Joins(Carol, '3');
            Reaches(Bogdan, Orbit, 3);
            AllSync();
            Syncs(Bogdan, driver =>
            {
                driver.StopPlaying(true);
                Assert.False(driver.IsStopDone);
            });
            Assert.True(pcs[Bogdan].Driver.IsStopDone);
            pcs[Bogdan].LeaveScene(true);
            AllAt(End.AddDays(1));
            AllSync(Ana, Carol);
            Assert.Empty(WaitsFor(Ana));
            Assert.Equal("1:Bogdan", WinnersOn(Ana));
            StartStage(Ana, Carol, End.AddDays(30));

            // Case 19f.
            AllAt(End.AddDays(5));
            pcs[Bogdan].NewGame();
            Reaches(Bogdan, Landing, 9);
            AllSync();
            AllAt(End.AddDays(31));
            AllSync(Ana, Carol);
            Assert.Equal(new[] { Bogdan }, WaitsFor(Ana));
            AllSync();
            Assert.Empty(WaitsFor(Ana));
            Assert.Equal("1:Bogdan 2:Bogdan", WinnersOn(Ana));
            AssertAllAgree();
        }

        /// <summary>Two start it with Carol before they hear of each other.</summary>
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void OfTwoNewEndsAtOnce_TheEarlierHolds(bool bogdanFlewInBetween)
        {
            FirstStageIsOver();
            Joins(Carol, '3');
            AllSync();
            Chooses(Carol, End.AddDays(40));
            AllSync();
            store.SetOnline(Ana, false);
            if (bogdanFlewInBetween)
            {
                Reaches(Bogdan, Minmus, 40);
                Syncs(Bogdan);
            }
            Accepts(Bogdan, Carol, End.AddDays(40));
            Chooses(Ana, End.AddDays(20));
            Assert.Equal(End.AddDays(20), pcs[Ana].Driver.CurrentEnd);
            store.SetOnline(Ana, true);
            AllSync();
            foreach (string name in pcs.Keys)
                Assert.Equal(End.AddDays(20), pcs[name].Driver.CurrentEnd);
            Assert.Equal("1:Ana", WinnersOn(Bogdan));

            AllAt(End.AddDays(21));
            AllSync();
            StartStage(Bogdan, Ana, End.AddDays(60));
            AllSync();
            Assert.Equal(End.AddDays(60), pcs[Ana].Driver.CurrentEnd);
            AssertAllAgree();
        }

        /// <summary>The earlier end comes when 25 newer standings are there, and the one that counted at it is still among them.</summary>
        [Fact]
        public void AnEarlierEnd_HeardOfManySharesLater_StillFindsWhatCounted()
        {
            FirstStageIsOver();
            Joins(Carol, '3');
            AllSync();
            Chooses(Carol, End.AddDays(90));
            AllSync();
            store.SetOnline(Ana, false);
            Chooses(Ana, End.AddDays(9));
            Assert.Equal(End.AddDays(9), pcs[Ana].Driver.CurrentEnd);
            Accepts(Bogdan, Carol, End.AddDays(90));
            Reaches(Bogdan, Minmus, 40);
            Syncs(Bogdan);
            // Nothing but the earlier end asks for this one: no date came with it.
            pcs[Bogdan].Flights[0].EndUT++;
            Syncs(Bogdan);
            int counts = LatestOf(Bogdan).Seq;
            pcs[Bogdan].Clock.SetUtc(End.AddDays(10));
            for (int share = 0; share < 25; share++)
            {
                pcs[Bogdan].Flights[0].EndUT++;
                pcs[Bogdan].Flights[0].Version++;
                Syncs(Bogdan);
                pcs[Bogdan].Clock.AdvanceReal(TimeSpan.FromDays(1));
            }
            Reaches(Bogdan, Duna, 60);
            Syncs(Bogdan);
            AllAt(pcs[Bogdan].Clock.UtcNow);
            store.SetOnline(Ana, true);
            AllSync();
            AllSync();
            Assert.Equal(End.AddDays(9), pcs[Bogdan].Driver.CurrentEnd);
            Assert.Equal("1:Ana 2:Bogdan", WinnersOn(Ana));
            RaceFinal second = pcs[Bogdan].Driver.Finals[1];
            Assert.DoesNotContain(Duna, BoardFixture.Held(second.Board));
            Assert.Contains(Minmus, BoardFixture.Held(second.Board));
            Assert.Equal(counts, second.Board.Players.Single(p => p.DisplayName == Bogdan).Applied.Seq);
            // Now nobody can bring an earlier one, and only what is needed stays.
            pcs[Bogdan].Clock.AdvanceReal(TimeSpan.FromDays(4));
            Syncs(Bogdan);
            Syncs(Bogdan);
            Assert.InRange(pcs[Bogdan].Files.Files.Keys.Count(f => f.StartsWith("own/standings/", StringComparison.Ordinal)), 20, 27);
            AssertAllAgree();
        }

        [Fact]
        public void AClockSetBackBetweenTwoExtensions_ChangesNoFinishedStage()
        {
            FirstStageIsOver();
            StartStage(Ana, Bogdan, End.AddDays(20));
            AllSync();
            Reaches(Bogdan, Minmus, 40);
            AllAt(End.AddDays(21));
            AllSync();
            StartStage(Ana, Bogdan, End.AddDays(60));
            AllSync();
            string before = string.Join("\n", pcs[Ana].Driver.Finals.Select(f => f.Describe()));

            pcs[Bogdan].Clock.SetUtc(End.AddDays(15));
            Reaches(Bogdan, Duna, 60);
            Syncs(Bogdan);
            AllAt(End.AddDays(22));
            AllSync();
            foreach (string name in new[] { Ana, Bogdan })
                Assert.Equal(before, string.Join("\n", pcs[name].Driver.Finals.Select(f => f.Describe())));
            AssertAllAgree();
        }

        /// <summary>A newcomer is not in the stages that are over, and begins the running one at 0.</summary>
        [Fact]
        public void WhoJoinsLater_CanWinTheRunningStage()
        {
            FirstStageIsOver();
            StartStage(Ana, Bogdan, End.AddDays(30));
            AllSync();
            Joins(Carol, '3');
            Reaches(Carol, Minmus, 12);
            AllSync();
            AllAt(End.AddDays(31));
            AllSync();
            Assert.Equal("1:Ana 2:Carol", WinnersOn(Bogdan));
            Assert.DoesNotContain(Carol, pcs[Bogdan].Driver.Finals[0].Board.Players.Select(p => p.DisplayName));
            AssertAllAgree();
        }

        /// <summary>Bogdan looks in the evening after the end only, with a flight that is first seen now.</summary>
        [Fact]
        public void TheFirstShareAfterTheEnd_SaysWhatCounts_AlsoWithNothingNewInIt()
        {
            Reaches(Bogdan, Orbit, 3);
            AllSync();
            AllAt(End.AddDays(1));
            Syncs(Bogdan);
            Standing latest = LatestOf(Bogdan);
            Assert.Equal(End, latest.Counts.At);
            Assert.Equal(latest.Seq - 1, latest.Counts.Share.Seq);
            Assert.Equal(RaceSync.NoteAfterEnd, latest.ShareNote);
            Syncs(Bogdan);
            Assert.Equal(latest.Seq, LatestOf(Bogdan).Seq);
        }
    }
}
