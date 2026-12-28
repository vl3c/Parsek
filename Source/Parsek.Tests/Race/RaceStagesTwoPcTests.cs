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
    public class RaceStagesTwoPcTests : IDisposable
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

        private void Extends(string name, DateTime to)
        {
            Syncs(name, driver => Assert.True(driver.Extend(to), name + " cannot go on; waits for " + string.Join(",", driver.WaitsFor)));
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
            Extends(Ana, End.AddDays(30));
            AllSync();
            Assert.Equal("1:Ana", WinnersOn(Bogdan));
            Assert.Null(pcs[Bogdan].Driver.WaitsFor.FirstOrDefault());
            Assert.Contains(said, s => s.Contains("Ana extended the game to "));
            Assert.Single(said.Where(s => s.StartsWith("You extended the game to ")));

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
            Extends(Bogdan, End.AddDays(30));
            AllAt(End.AddDays(31));
            AllSync();
            Assert.Equal("1:Ana 2:Bogdan", WinnersOn(Ana));
            AssertAllAgree();
        }

        /// <summary>Case 19c.</summary>
        [Fact]
        public void TheNewEnd_WaitsForWhoHasNotSyncedSinceTheEnd()
        {
            Reaches(Ana, Orbit, 3);
            AllSync();
            AllAt(End.AddDays(1));
            Syncs(Ana);
            Assert.Equal(new[] { Bogdan }, WaitsFor(Ana));
            Assert.False(pcs[Ana].Driver.Extend(End.AddDays(30)));
            Syncs(Bogdan);
            Syncs(Ana);
            Assert.True(pcs[Ana].Driver.CanExtend);
            Assert.False(pcs[Ana].Driver.Extend(End.AddDays(7)), "less than 7 days ahead");
            Assert.False(pcs[Ana].Driver.Extend(End.AddDays(200)), "more than half a year ahead");
            Assert.True(pcs[Ana].Driver.Extend(End.AddDays(9)));
        }

        /// <summary>Case 19c: stopped before the end. The points stay.</summary>
        [Fact]
        public void WhoStopped_IsNotWaitedFor_UntilTheyPlayAgain()
        {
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
            Syncs(Ana);
            Assert.Empty(WaitsFor(Ana));
            Assert.Equal("1:Bogdan", WinnersOn(Ana));
            Extends(Ana, End.AddDays(30));

            // Case 19f.
            AllAt(End.AddDays(5));
            pcs[Bogdan].NewGame();
            Reaches(Bogdan, Landing, 9);
            AllSync();
            AllAt(End.AddDays(31));
            Syncs(Ana);
            Assert.Equal(new[] { Bogdan }, WaitsFor(Ana));
            AllSync();
            Assert.Empty(WaitsFor(Ana));
            Assert.Equal("1:Bogdan 2:Bogdan", WinnersOn(Ana));
            AssertAllAgree();
        }

        /// <summary>Case 19d.</summary>
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void OfTwoNewEndsAtOnce_TheEarlierHolds(bool bogdanFlewInBetween)
        {
            FirstStageIsOver();
            store.SetOnline(Ana, false);
            if (bogdanFlewInBetween)
            {
                Reaches(Bogdan, Minmus, 40);
                Syncs(Bogdan);
            }
            Extends(Bogdan, End.AddDays(40));
            Extends(Ana, End.AddDays(20));
            store.SetOnline(Ana, true);
            AllSync();
            foreach (string name in pcs.Keys)
                Assert.Equal(End.AddDays(20), pcs[name].Driver.CurrentEnd);
            Assert.Contains(said, s => s.Contains("Ana extended the game to "));
            Assert.Equal("1:Ana", WinnersOn(Bogdan));

            AllAt(End.AddDays(21));
            AllSync();
            Extends(Bogdan, End.AddDays(60));
            AllSync();
            Assert.Equal(End.AddDays(60), pcs[Ana].Driver.CurrentEnd);
            AssertAllAgree();
        }

        /// <summary>The earlier end comes when 25 newer standings are there, and the one that counted at it is still among them.</summary>
        [Fact]
        public void AnEarlierEnd_HeardOfManySharesLater_StillFindsWhatCounted()
        {
            FirstStageIsOver();
            store.SetOnline(Ana, false);
            Extends(Ana, End.AddDays(9));
            Extends(Bogdan, End.AddDays(90));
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
            pcs[Ana].Clock.SetUtc(pcs[Bogdan].Clock.UtcNow);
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

        /// <summary>Bogdan stopped, comes back without the folder and goes on alone from the same end.</summary>
        [Fact]
        public void WhoStoppedAndGoesOnAlone_TakesTheOthersEnds_WhenTheyMeet()
        {
            FirstStageIsOver();
            Joins(Carol, '3');
            AllSync();
            Syncs(Bogdan, driver => driver.StopPlaying(true));
            Syncs(Ana);
            store.SetOnline(Bogdan, false);
            pcs[Bogdan].NewGame();
            Extends(Bogdan, End.AddDays(10));
            Extends(Ana, End.AddDays(20));
            AllSync(Ana, Carol);
            Reaches(Carol, Landing, 7);
            AllSync(Ana, Carol);
            AllAt(End.AddDays(21));
            AllSync(Ana, Carol);
            Assert.Empty(WaitsFor(Ana));
            Extends(Carol, End.AddDays(50));
            AllSync(Ana, Carol);
            Assert.Equal("1:Ana 2:Carol", WinnersOn(Ana));

            Reaches(Bogdan, Duna, 60);
            store.SetOnline(Bogdan, true);
            AllSync();
            Assert.Equal(End.AddDays(50), pcs[Bogdan].Driver.CurrentEnd);
            Assert.Equal("1:Ana 2:Carol", WinnersOn(Bogdan));
            AllAt(End.AddDays(51));
            AllSync();
            Assert.Equal("1:Ana 2:Carol 3:Bogdan", WinnersOn(Ana));
            AssertAllAgree();
        }

        [Fact]
        public void AClockSetBackBetweenTwoExtensions_ChangesNoFinishedStage()
        {
            FirstStageIsOver();
            Extends(Ana, End.AddDays(20));
            AllSync();
            Reaches(Bogdan, Minmus, 40);
            AllAt(End.AddDays(21));
            AllSync();
            Extends(Ana, End.AddDays(60));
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
            Extends(Ana, End.AddDays(30));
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
