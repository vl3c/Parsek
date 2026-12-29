using System;
using System.Collections.Generic;
using System.Linq;
using Parsek.Tests.Generators;
using Parsek.Tests.Race.Sim;
using Xunit;

namespace Parsek.Tests.Race
{
    // What goes wrong between two PCs over several ends: a game loaded again, files that come late, two computers of one player.
    public partial class RaceStagesTwoPcTests
    {
        private void LoadsAgain(string name)
        {
            pcs[name].LeaveScene(true);
            pcs[name].NewGame();
        }

        /// <summary>The first look of a visit reads the rivals' cached shares with the end in the game's file, which is not the current one.</summary>
        [Fact]
        public void ALoadedGame_HasTheSameResults_AfterEveryStage()
        {
            FirstStageIsOver();
            foreach (KeyValuePair<double, string> stage in new Dictionary<double, string> { { 30, Minmus }, { 60, Duna } })
            {
                StartStage(Ana, Bogdan, End.AddDays(stage.Key));
                AllSync();
                Reaches(Bogdan, stage.Value, 40);
                AllSync();
                AllAt(End.AddDays(stage.Key + 1));
                AllSync();
                string before = ResultsOn(Ana);
                Assert.EndsWith("Bogdan", WinnersOn(Ana));
                said.Clear();
                foreach (string name in new[] { Ana, Bogdan })
                {
                    LoadsAgain(name);
                    pcs[name].EnterScene();
                    Runs(pcs[name]);
                    Assert.Equal(before, ResultsOn(name));
                }
                AllSync();
                Assert.Equal(before, ResultsOn(Ana));
                Assert.Empty(said);
            }
        }

        /// <summary>Bogdan and Carol know the same stage with a later end than the one that holds, and have not synced since that one.</summary>
        [Fact]
        public void WhoStartedTheSameStageWithALaterEnd_IsWaitedFor()
        {
            FirstStageIsOver();
            Joins(Carol, '3');
            AllSync();
            Chooses(Carol, End.AddDays(40));
            AllSync();
            store.SetOnline(Ana, false);
            Accepts(Bogdan, Carol, End.AddDays(40));
            Syncs(Carol);
            Chooses(Ana, End.AddDays(20));
            Syncs(Ana);
            store.SetOnline(Ana, true);
            store.RunUntilQuiet();
            Syncs(Ana);
            Assert.Equal(End.AddDays(20), pcs[Ana].Driver.CurrentEnd);
            AllAt(End.AddDays(21));
            Syncs(Ana);
            Assert.Equal(new[] { Bogdan, Carol }, WaitsFor(Ana));
            AllSync();
            Assert.Empty(WaitsFor(Ana));
            AssertAllAgree();
        }

        /// <summary>
        /// Bogdan was away from before the first end until after the second. The share of Carol that counts for stage 1 can be read a poll later than
        /// her newest one: until then what she gained in stage 2 is not known.
        /// </summary>
        [Fact]
        public void AWinner_IsNotDeclared_WhileAShareThatCountedBeforeIsOnItsWay()
        {
            Joins(Carol, '3');
            Reaches(Ana, Orbit, 3);
            AllSync();
            store.SetOnline(Bogdan, false);
            Reaches(Carol, Duna, 8);
            Syncs(Carol);
            int counted = LatestOf(Carol).Seq;
            AllAt(End.AddDays(1));
            AllSync(Ana, Carol);
            StartStage(Ana, Carol, End.AddDays(20));
            AllSync(Ana, Carol);
            Reaches(Ana, Minmus, 40);
            AllSync(Ana, Carol);
            AllAt(End.AddDays(21));
            AllSync(Ana, Carol);
            Assert.Equal("1:Carol 2:Ana", WinnersOn(Ana));
            said.Clear();
            store.SetOnline(Bogdan, true);
            store.RunUntilQuiet();
            pcs[Bogdan].SharedFileHeld = RacePaths.SharedStandings(pcs[Carol].PlayerId) + "/" + RaceFileNames.Standing(counted);
            Syncs(Bogdan);
            Assert.Equal(1, Said("Stage 2 has ended: so far "));
            Assert.DoesNotContain(said, s => s.Contains(" wins"));
            said.Clear();
            pcs[Bogdan].SharedFileHeld = null;
            Syncs(Bogdan);
            Assert.Equal("1:Carol 2:Ana", WinnersOn(Bogdan));
            Assert.Equal(1, Said("Everybody has synced: Ana wins"));
            Assert.Equal(1, Said("Carol won stage 1"));
            Assert.Equal(2, said.Count);
            AllSync();
            AssertAllAgree();
        }

        /// <summary>
        /// A second computer shared as Ana before the end. After it Ana's own game says which of her shares counts, and that is an earlier one than the
        /// last from before the end.
        /// </summary>
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void WhatAPlayersOwnGameNames_Counts_AlsoWithTwoComputers(bool bogdanStartsOver)
        {
            Reaches(Ana, Orbit, 3);
            AllSync();
            const string Laptop = "Laptop";
            store.AddMachine(Laptop);
            store.SetOnline(Laptop, false);
            store.SetOnline(Laptop, true);
            store.RunUntilQuiet();
            var laptop = new RaceSimMachine(store, Laptop, pcs[Ana].PlayerId, pcs[Ana].Clock.UtcNow);
            laptop.Race.EndRealTime = End;
            foreach (var file in pcs[Ana].Files.Files)
                laptop.Files.Files[file.Key] = file.Value;
            laptop.Flights.AddRange(pcs[Ana].Flights);
            laptop.Milestones.AddRange(pcs[Ana].Milestones);
            laptop.EnterScene();
            Runs(laptop);
            laptop.LeaveScene();
            laptop.Clock.AdvanceReal(TimeSpan.FromMinutes(5));
            laptop.Flights.Add(new FakePublicState.Flight { Id = "lap1", Tree = "t-lap1", EndUT = BoardFixture.Day(400) });
            laptop.Milestones.Add(new PublicMilestone { MilestoneId = Landing, UT = BoardFixture.Day(9), RecordingId = "lap1" });
            laptop.EnterScene();
            Runs(laptop);
            laptop.LeaveScene(true);
            store.RunUntilQuiet();
            AllAt(End.AddDays(1));
            AllSync();
            if (bogdanStartsOver)
            {
                LoadsAgain(Bogdan);
                foreach (string file in pcs[Bogdan].Files.Files.Keys.Where(k => k.StartsWith("rivals/", StringComparison.Ordinal)).ToArray())
                    pcs[Bogdan].Files.Files.Remove(file);
                pcs[Bogdan].LoseRivals();
                Syncs(Bogdan);
            }
            Assert.Equal(1, LatestOf(Ana).Counts.Share.Seq);
            Assert.Equal(pcs[Ana].Driver.Finals.Last().Describe(), pcs[Bogdan].Driver.Finals.Last().Describe());
        }

        /// <summary>
        /// Three players for weeks: offline spells, files that come late, in parts or in another order, wrong clocks, caches lost, visits cut short, stages
        /// chosen at any time. Once all files are everywhere, every PC has the same results.
        /// </summary>
        [Theory]
        [InlineData(2040)]
        [InlineData(3021)]
        [InlineData(3024)]
        public void RandomGames_EndWithTheSameResultsEverywhere(int seed)
        {
            var random = new Random(seed + 5000);
            RaceLadder ladder;
            Assert.True(RaceLadder.TryGet(pcs[Ana].Race.LadderId, out ladder));
            string[] milestones = ladder.Rows.Where(row => !row.IsSet).Select(row => row.Id).Take(40).ToArray();
            Joins(Carol, '3');
            foreach (RaceSimMachine pc in pcs.Values)
                pc.Race.NoRetakes = seed % 2 == 0;
            string[] names = pcs.Keys.ToArray();
            AllSync();
            foreach (string name in names)
            {
                var policy = store.Policy(name);
                policy.MaxDelayTicks = random.Next(6);
                policy.ReorderPerMille = random.Next(3) * 200;
                policy.PartialPerMille = random.Next(3) * 150;
                policy.PlaceholderPerMille = random.Next(3) * 150;
            }
            DateTime now = Start;
            for (int step = 0; step < 70; step++)
            {
                now = now.AddHours(random.Next(1, 50));
                AllAt(now);
                RaceSimMachine pc = pcs[names[random.Next(3)]];
                if (seed % 3 == 0 && random.Next(8) == 0)
                    pc.Clock.SetUtc(now.AddDays(random.Next(-12, 12)));
                if (random.Next(4) == 0)
                    LoadsAgain(pc.Name);
                int does = random.Next(12);
                if (does == 4)
                {
                    store.SetOnline(pc.Name, !store.IsOnline(pc.Name));
                    continue;
                }
                if (does <= 3)
                {
                    string milestone = milestones[random.Next(milestones.Length)];
                    if (!pc.Milestones.Exists(m => m.MilestoneId == milestone))
                        Reaches(pc.Name, milestone, 1 + random.Next(300));
                }
                for (int visit = 1 + random.Next(3); visit > 0; visit--)
                {
                    pc.LeaveScene();
                    bool flies = random.Next(6) == 0;
                    pc.EnterScene(flies);
                    PlaysOn(pc, random);
                    if (!flies && does >= 6 && does <= 9 && pc.Driver.CanChoose)
                    {
                        DateTime? theirs = pc.Driver.Offered?.To;
                        pc.Driver.Choose(theirs.HasValue && random.Next(2) == 0 ? theirs : pc.Clock.UtcNow.Date.AddDays(8 + random.Next(20)));
                        PlaysOn(pc, random);
                    }
                    if (flies)
                        pc.LeaveScene();
                    store.Advance(random.Next(4));
                    pc.Clock.AdvanceReal(TimeSpan.FromMinutes(2));
                }
            }
            AllAt(now.AddHours(1));
            foreach (string name in names)
            {
                store.SetOnline(name, true);
                var policy = store.Policy(name);
                policy.MaxDelayTicks = policy.ReorderPerMille = policy.PartialPerMille = policy.PlaceholderPerMille = 0;
            }
            for (int round = 0; round < 5; round++)
                AllSync();
            Assert.True(pcs[Ana].Driver.Finals.Count > 1, "no second stage was ever over");
            string[] results = names.Select(name => string.Join("\n", pcs[name].Driver.Finals.Select(f => f.Describe()))).ToArray();
            Assert.Equal(results[0], results[1]);
            Assert.Equal(results[0], results[2]);
            Assert.DoesNotContain(log, l => l.Contains("[ERROR]"));
        }

        /// <summary>To the end, or the player leaves in between, while the shared folder goes on by itself.</summary>
        private void PlaysOn(RaceSimMachine pc, Random random)
        {
            int frames = random.Next(3) == 0 ? random.Next(40) : 5000;
            for (int frame = 0; frame < frames && pc.Frame(); frame++)
            {
                if (random.Next(5) == 0)
                    store.Advance(1);
            }
        }
    }
}
