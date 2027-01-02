using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Parsek.Tests.Generators;
using Parsek.Tests.Race.Sim;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Several PCs exchange a race over a synced folder in memory (multiplayer T-18; design 6.3, 7.5, 7.6), with
    /// the real driver, export and copy-out on each. A failure names its run, and <see cref="RaceSim.Run"/>
    /// with that shape and number does the same again.
    /// </summary>
    [Collection("Sequential")]
    public class RaceSyncSimulatorTests : IDisposable
    {
        private const int Runs = 40;
        private static readonly DateTime Eight = new DateTime(2026, 12, 23, 20, 0, 0, DateTimeKind.Utc);
        private static readonly string Ana = InMemoryRaceFolder.PlayerId('1');
        private static readonly string Ben = InMemoryRaceFolder.PlayerId('2');

        private static readonly string Cat = InMemoryRaceFolder.PlayerId('3');
        private readonly List<string> screen = new List<string>();

        public RaceSyncSimulatorTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => { };
            ParsekLog.ScreenMessageSinkForTesting = (text, seconds) => screen.Add(text);
            RaceGate.Clear(out _);
            RaceFreeze.ResetForTesting();
        }

        public void Dispose()
        {
            RaceFreeze.ResetForTesting();
            RaceGate.Clear(out _);
            SettledSceneNotices.Clear();
            ParsekLog.ResetTestOverrides();
        }

        // ------------------------------------------------------------------ drawn runs

        /// <summary>
        /// The rules hold after every frame and all PCs agree at the end; and what the shape is about did
        /// happen, or the runs would prove nothing.
        /// </summary>
        [Theory]
        [InlineData("Race")]
        [InlineData("Meddled")]
        [InlineData("TwoPcsOneSeat")]
        [InlineData("LostDirectory")]
        [InlineData("LongRace")]
        public void WhateverHappens_TheRulesHold(string shapeName)
        {
            var shape = (SimShape)Enum.Parse(typeof(SimShape), shapeName);
            var acts = new HashSet<SimAct>();
            var controls = new HashSet<SimEventKind>();
            int taken = 0, exported = 0;
            // And two in which an own standing that does not read once took a flight from the rivals, and one in
            // which no rival had seen the flight of such a standing.
            // One in which a player goes through three scenes while a rival's file is still coming in, and one in
            // which nobody plays on for a while after the race directory went. One in which it goes while an older save is
            // looked at, and one with a standing that is damaged before it was ever out. Of two PCs on one seat: both stop,
            // twice, a rival has the file of the one that stops, and one is killed while it gives its standings other numbers.
            // And one in which somebody damages the race file before a player joins. Two long ones in which a rival's
            // standing gets here as the scene ends.
            int[] more = shape == SimShape.Meddled ? new[] { 615, 1280, 5423, 1083, 6467 }
                : shape == SimShape.Race ? new[] { 1273 }
                : shape == SimShape.LongRace ? new[] { 460, 517 }
                : shape == SimShape.TwoPcsOneSeat ? new[] { 149, 802, 1052, 5126, 10544 }
                : shape == SimShape.LostDirectory ? new[] { 3849, 852 } : new int[0];
            // Two PCs on one seat take twice as long to come to rest.
            foreach (int seed in Enumerable.Range(1, shape == SimShape.TwoPcsOneSeat ? Runs * 3 / 4 : Runs).Concat(more))
            {
                RaceSim sim = RaceSim.Run(shape, seed);
                acts.UnionWith(sim.Acts.Keys);
                controls.UnionWith(sim.Schedule.Events.Select(e => e.Kind));
                taken += sim.Checks.Taken;
                exported += sim.Checks.Exported;
            }
            Assert.Empty(ActsOf(shape).Except(acts));
            Assert.Empty(ControlsOf(shape).Except(controls));
            Assert.True(exported > 2 * Runs, "standings written: " + exported);
            Assert.True(taken > Runs, "standings taken of a rival: " + taken);
        }

        private static IEnumerable<SimAct> ActsOf(SimShape shape)
        {
            return ((SimAct[])Enum.GetValues(typeof(SimAct)))
                .Where(a => shape == SimShape.Meddled || a != SimAct.Meddle && a != SimAct.OwnFileLost);
        }

        private static IEnumerable<SimEventKind> ControlsOf(SimShape shape)
        {
            var byAPerson = new[] { SimEventKind.ForeignEdit, SimEventKind.ForeignRename, SimEventKind.LocalDelete };
            return SimSchedule.ControlKinds.Where(k => shape == SimShape.Meddled
                || !byAPerson.Contains(k) && (k != SimEventKind.ConflictCopy || shape == SimShape.TwoPcsOneSeat));
        }

        [Fact]
        public void ARun_IsTheSameEveryTime()
        {
            RaceSim first = RaceSim.Run(SimShape.Meddled, 7), again = RaceSim.Run(SimShape.Meddled, 7);
            Assert.Equal(first.Trace, again.Trace);
            Assert.Equal(first.Schedule.ToText(), again.Schedule.ToText());
            Assert.NotEqual(first.Trace, RaceSim.Run(SimShape.Meddled, 8).Trace);
        }

        /// <summary>Each planted defect is found by the rule that is there for it, and its failure can be repeated. No run
        /// before <c>from</c> meets it, and looking costs seconds.</summary>
        [Theory]
        [InlineData("StandingBeforeItsFiles", "order", 1)]
        [InlineData("StandingKeptBack", "agree", 1)]
        [InlineData("OlderStandingShown", "agree", 1)]
        [InlineData("HeldMissionLeftOut", "vanished", 20)]
        // In the first 700 runs only 231 finds this one by its rule.
        [InlineData("LookTakenForPlayingOn", "look", 200)]
        [InlineData("SaysItAgain", "log", 1)]
        [InlineData("NumberGivenTwice", "number", 1)]
        [InlineData("HeldMissionKeepsNobodyWaiting", "ahead", 225)]
        [InlineData("RivalFileGone", "count", 1)]
        public void APlantedDefect_IsFound(string plantName, string rule, int from)
        {
            var plant = (SimPlant)Enum.Parse(typeof(SimPlant), plantName);
            var found = new List<string>();
            for (int seed = from; seed < from + 3 * Runs; seed++)
            {
                try
                {
                    RaceSim.Run(SimShape.Race, seed, plant);
                }
                catch (SimFailure failure)
                {
                    found.Add(failure.Rule);
                    if (failure.Rule != rule)
                        continue;
                    Assert.StartsWith("RaceSim.Run(SimShape.Race, " + seed.ToString(CultureInfo.InvariantCulture) + ", SimPlant." + plant + ") step ", failure.Message);
                    Assert.Equal(failure.Message, Assert.Throws<SimFailure>(() => RaceSim.Run(SimShape.Race, seed, plant)).Message);
                    return;
                }
            }
            Assert.Fail(plant + " was not found by '" + rule + "', but by: " + string.Join(" ", found));
        }

        // ------------------------------------------------------------------ told runs

        private static FakeSyncedStore NewFolder()
        {
            var store = new FakeSyncedStore(SimSchedule.FromSeed(18));
            store.AddMachine("Ana");
            store.AddMachine("Ben");
            store.Write("Ana", RaceManifestCodec.RaceFileName, Text(InMemoryRaceFolder.RaceCfg()));
            store.RunUntilQuiet();
            return store;
        }

        private static FakeSyncedStore Folder()
        {
            FakeSyncedStore store = NewFolder();
            store.Write("Ana", RacePaths.SharedPlayer(Ana) + "/player.cfg", Text(InMemoryRaceFolder.PlayerCfg(Ana)));
            store.RunUntilQuiet();
            return store;
        }

        private static byte[] Text(ConfigNode node)
        {
            return System.Text.Encoding.UTF8.GetBytes(InMemoryRaceFolder.CfgText(node));
        }

        /// <returns>The frames that had work.</returns>
        private static int Scene(RaceSimMachine m)
        {
            m.EnterScene();
            int frames = 0;
            while (m.Frame())
                Assert.True(++frames < 1000, "it does not end");
            m.LeaveScene();
            return frames;
        }

        [Fact]
        public void AStanding_CountsOnceItsLastFileIsThere_InWhateverOrderTheyArrive()
        {
            FakeSyncedStore from = Folder();
            var ana = new RaceSimMachine(from, "Ana", Ana, Eight);
            ana.Flights.Add(new FakePublicState.Flight { Id = "a" });
            Scene(ana);
            string[] before = from.List("Ana", "").Select(f => f.Path).ToArray();
            ana.Flights.Add(new FakePublicState.Flight { Id = "b", Tree = "t2" });
            Scene(ana);
            string[] files = from.List("Ana", "").Select(f => f.Path).Except(before).ToArray();
            Assert.Equal(4, files.Length);

            foreach (string[] order in Orders(files))
            {
                FakeSyncedStore to = Folder();
                foreach (string path in before)
                    Bring(from, to, path);
                var ben = new RaceSimMachine(to, "Ben", Ben, Eight);
                for (int i = 0; i < order.Length; i++)
                {
                    Scene(ben);
                    Assert.Equal(1, RaceSim.Rival(ben, Ana).Seq);
                    Bring(from, to, order[i]);
                }
                Scene(ben);
                Assert.Equal(new[] { "a", "b" }, RaceSim.Rival(ben, Ana).Recordings.Select(r => r.Id));
            }
        }

        private static void Bring(FakeSyncedStore from, FakeSyncedStore to, string path)
        {
            byte[] bytes;
            Assert.True(from.TryPeek("Ana", path, out bytes), path);
            to.ForeignEdit(path, bytes);
            to.RunUntilQuiet();
        }

        private static IEnumerable<string[]> Orders(string[] of)
        {
            return of.Length <= 1 ? new[] { of }
                : of.SelectMany(first => Orders(of.Where(x => x != first).ToArray()).Select(rest => new[] { first }.Concat(rest).ToArray()));
        }

        [Fact]
        public void APlayerWhoWasOfflineForDays_SharesAllOfItInOrder_OnceHeIsBack()
        {
            var said = new List<string>();
            ParsekLog.TestSinkForTesting = said.Add;
            FakeSyncedStore store = Folder();
            store.Policy("Ben").PartialPerMille = 500;
            store.Policy("Ben").ReorderPerMille = 500;
            store.Policy("Ben").MaxDelayTicks = 9;
            RaceSimMachine ana = new RaceSimMachine(store, "Ana", Ana, Eight), ben = new RaceSimMachine(store, "Ben", Ben, Eight);
            store.SetOnline("Ana", false);
            for (int day = 1; day <= 20; day++)
            {
                ana.Flights.Add(new FakePublicState.Flight { Id = "a" + day, Tree = "t" + day % 4 });
                Scene(ana);
                ana.NewGame();
                ana.Clock.AdvanceReal(TimeSpan.FromDays(1));
                store.RunUntilQuiet();
                Scene(ben);
                Assert.Null(RaceSim.Rival(ben, Ana));
            }
            store.SetOnline("Ana", true);
            int last = 0;
            while (store.PendingCount > 0)
            {
                store.Advance();
                Scene(ben);
                Standing seen = RaceSim.Rival(ben, Ana);
                // A file that is half there in three polls counts as changed, until it is whole.
                if ((seen != null ? seen.Seq : 0) < last)
                    Assert.Equal(new[] { WitnessLog.Mark(WitnessLog.WordChanged) }, ben.VerdictOf(Ana).Value.Marks);
                last = seen != null ? seen.Seq : 0;
            }
            Assert.Empty(ben.VerdictOf(Ana).Value.Marks);
            Assert.Equal(20, last);
            Assert.Equal(20, RaceSim.Rival(ben, Ana).Recordings.Count);
            Assert.Equal(Enumerable.Range(1, 20).Select(RaceFileNames.Standing),
                store.List("Ben", RacePaths.SharedStandings(Ana)).Select(f => f.Path.Substring(f.Path.LastIndexOf('/') + 1)));
        }

        /// <summary>
        /// R9-02: the numbers of a player go out with his flights, both PCs name the same holder, and a standing that came in is no
        /// reason to write one.
        /// </summary>
        [Fact]
        public void TheNumbers_NameOneHolderOnBothPcs_AndNobodyAnswersThem()
        {
            FakeSyncedStore store = Folder();
            store.Write("Ana", RacePaths.SharedPlayer(Ben) + "/player.cfg", Text(InMemoryRaceFolder.PlayerCfg(Ben)));
            store.RunUntilQuiet();
            RaceSimMachine ana = new RaceSimMachine(store, "Ana", Ana, Eight), ben = new RaceSimMachine(store, "Ben", Ben, Eight);
            RaceSimMachine[] both = { ana, ben };
            Action<RaceSimMachine, string, double> finds = (m, anomaly, ut) => m.Milestones.Add(new PublicMilestone { MilestoneId = anomaly, UT = ut, RecordingId = m.Flights[0].Id });
            ana.Flights.Add(new FakePublicState.Flight { Id = "a1" });
            ben.Flights.Add(new FakePublicState.Flight { Id = "b1" });
            ben.Flights.Add(new FakePublicState.Flight { Id = "b2", Tree = "t2" });
            finds(ana, "POIMunUFO", 40);
            finds(ben, "POIMunUFO", 30);
            finds(ben, "POIMunRandolith", 60);
            Action plays = () =>
            {
                for (int i = 0; i < 3; i++)
                    Round(store, both);
            };
            Func<RaceSimMachine, StatBoard> seenOn = m =>
            {
                m.EnterScene();
                while (m.Frame()) { }
                StatBoard seen = m.Driver.Stats;
                m.LeaveScene();
                return seen;
            };
            plays();
            foreach (StatBoard board in both.Select(seenOn))
            {
                Assert.Equal("most-anomalies=" + Ben + "@2", board.HoldersText());
                Assert.Equal(new double[] { 1, 2 }, board.Lines.Single(l => l.Entry.Id == "launches").Cells.Select(c => c.Shared.Value));
                Assert.Equal(new[] { 0, 1 }, board.HeldCounts);
            }
            Assert.Equal(new[] { 1, 1 }, new[] { RaceSim.Rival(ben, Ana).Seq, RaceSim.Rival(ana, Ben).Seq });

            // The same number, earlier: Ana holds it now, and only she wrote a standing.
            finds(ana, "POIMunRandolith", 50);
            plays();
            Assert.All(both.Select(seenOn), board => Assert.Equal("most-anomalies=" + Ana + "@2", board.HoldersText()));
            Assert.Equal(new[] { 2, 1 }, new[] { RaceSim.Rival(ben, Ana).Seq, RaceSim.Rival(ana, Ben).Seq });

            // Rows that come with a name, a world or a date, and a sea that a planet pack may have.
            Action<RaceSimMachine, string, double, double> has = (m, id, value, ut) =>
                m.Numbers.Add(new StandingStat { Id = id, RuleNumber = 1, Value = value, UT = ut, RecordingId = double.IsNaN(ut) ? null : m.Flights[0].Id });
            has(ana, "supply/Ore", 40, 50);
            has(ana, "supply/Kerosene (RP-1)", 7, 50);
            has(ana, "splashdown/Kerbin", 50, 50);
            has(ana, "peak/Mun", 3000, 60);
            has(ben, "supply/Ore", 90, 60);
            has(ben, "splashdown/Kerbin", 30, 30);
            has(ben, "closest-to-pad", 12, 30);
            plays();
            string all = "splashdown/Kerbin=" + Ben + "@30 peak/Mun=" + Ana + "@3000 most-anomalies=" + Ana + "@2 supply/Kerosene (RP-1)=" + Ana + "@7 supply/Ore=" + Ben
                + "@90 closest-to-pad=" + Ben + "@12";
            foreach (StatBoard board in both.Select(seenOn))
            {
                Assert.Equal(all, board.HoldersText());
                // The first splashdown is a milestone and no record.
                Assert.Equal(new[] { 3, 2 }, board.HeldCounts);
            }
            Assert.Equal(new[] { 3, 2 }, new[] { RaceSim.Rival(ben, Ana).Seq, RaceSim.Rival(ana, Ben).Seq });

            // That a rival's flag was visited changes with the rival's flags: it is no reason for a standing, and goes with the next one.
            has(ana, "rival-flags", 1, double.NaN);
            plays();
            Assert.Equal(new[] { 3, 2 }, new[] { RaceSim.Rival(ben, Ana).Seq, RaceSim.Rival(ana, Ben).Seq });
            has(ana, "dive/Eve", 200, 70);
            plays();
            Assert.Equal(new[] { 4, 2 }, new[] { RaceSim.Rival(ben, Ana).Seq, RaceSim.Rival(ana, Ben).Seq });
            Assert.All(both.Select(seenOn), board => Assert.Equal(1, board.Lines.Single(l => l.RowId == "rival-flags").Cells.Count(c => c?.Shared.Value == 1)));
        }

        // ------------------------------------------------------------------ two on one site

        /// <summary>Ana, Ben and Cat, who joined in one second, each on a PC that did not know of the others yet.</summary>
        private static RaceSimMachine[] JoinedAtOnce(FakeSyncedStore store, int players)
        {
            var all = new List<RaceSimMachine>();
            foreach (KeyValuePair<string, string> player in new Dictionary<string, string> { { "Ana", Ana }, { "Ben", Ben }, { "Cat", Cat } }.Take(players))
            {
                if (player.Key == "Cat")
                    store.AddMachine("Cat");
                store.RunUntilQuiet();
                store.SetOnline(player.Key, false);
                var m = new RaceSimMachine(store, player.Key, player.Value, Eight);
                m.Join(2);
                all.Add(m);
            }
            return all.ToArray();
        }

        private static int[] Sites(IEnumerable<RaceSimMachine> players)
        {
            return players.Select(m => m.Site).ToArray();
        }

        private static int SaysSite(FakeSyncedStore store, RaceSimMachine on, string player)
        {
            return RaceSim.Rival(on, player).Look.SiteSlot;
        }

        /// <summary>A scene of each, in this order, and their PCs come online after it.</summary>
        private static void Round(FakeSyncedStore store, IEnumerable<RaceSimMachine> order)
        {
            foreach (RaceSimMachine m in order)
            {
                Scene(m);
                store.SetOnline(m.Name, true);
                store.RunUntilQuiet();
            }
        }

        private List<string> MovesTold()
        {
            return screen.FindAll(m => m.Contains("joined at the same moment"));
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void TwoWhoJoinedAtOnce_EndOnTwoSites_AndOnlyTheLaterIsTold(bool laterPlaysFirst)
        {
            FakeSyncedStore store = NewFolder();
            RaceSimMachine[] both = JoinedAtOnce(store, 2);
            RaceSimMachine ana = both[0], ben = both[1];
            IEnumerable<RaceSimMachine> order = laterPlaysFirst ? both.Reverse() : both;
            // Each shares a standing with no flight before he knows of the other.
            Scene(ana);
            Scene(ben);
            store.SetOnline("Ana", true);
            store.SetOnline("Ben", true);
            store.RunUntilQuiet();
            Assert.Equal(new[] { 2, 2 }, Sites(both));

            Round(store, order);
            Assert.Equal("Ana joined at the same moment and has KSC C. Yours is now KSC B, from the next scene on.",
                Assert.Single(MovesTold()));
            // The scene he is in stays where it is.
            Assert.Equal(new[] { 2, 2 }, Sites(both));

            Round(store, order);
            Assert.Equal(new[] { 2, 1 }, Sites(both));
            Assert.Equal(1, SaysSite(store, ana, Ben));
            Assert.Equal(2, SaysSite(store, ben, Ana));

            int anaSeq = RaceSim.Rival(ben, Ana).Seq, benSeq = RaceSim.Rival(ana, Ben).Seq;
            foreach (RaceSimMachine m in both)
                m.NewGame();
            Round(store, order);
            Assert.Equal(new[] { 2, 1 }, Sites(both));
            Assert.Single(MovesTold());
            Assert.Equal(new[] { anaSeq, benSeq }, new[] { RaceSim.Rival(ben, Ana).Seq, RaceSim.Rival(ana, Ben).Seq });
        }

        [Fact]
        public void ThreeOnOneSite_FromTheSameFiles_ReachTheSameAnswer_InEveryOrder()
        {
            foreach (string[] order in Orders(new[] { "Ana", "Ben", "Cat" }))
            {
                FakeSyncedStore store = NewFolder();
                RaceSimMachine[] all = JoinedAtOnce(store, 3);
                foreach (RaceSimMachine m in all)
                    store.SetOnline(m.Name, true);
                store.RunUntilQuiet();
                Round(store, order.Select(name => all.Single(m => m.Name == name)));
                Round(store, all);
                Assert.Equal(new[] { 2, 1, 3 }, Sites(all));
            }
        }

        /// <summary>Whoever comes online later knows more, so who gets which site can differ, but nobody shares one.</summary>
        [Fact]
        public void ThreeOnOneSite_WhoComeOnlineOneByOne_EndOnThreeSites()
        {
            foreach (string[] order in Orders(new[] { "Ana", "Ben", "Cat" }))
            {
                FakeSyncedStore store = NewFolder();
                RaceSimMachine[] all = JoinedAtOnce(store, 3), inOrder = order.Select(name => all.Single(m => m.Name == name)).ToArray();
                for (int i = 0; i < 4; i++)
                    Round(store, inOrder);
                Assert.Equal(2, all[0].Site);
                Assert.Equal(new[] { 1, 2, 3 }, Sites(all).OrderBy(s => s));
                foreach (RaceSimMachine m in all)
                    Assert.All(all.Where(o => o != m), o => Assert.Equal(m.Site, SaysSite(store, o, m.PlayerId)));
            }
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void TheLaterOne_StaysOnceHeHasLaunched(bool hasSharedIt)
        {
            FakeSyncedStore store = NewFolder();
            RaceSimMachine[] all = JoinedAtOnce(store, 3);
            RaceSimMachine ben = all[1];
            if (hasSharedIt)
                ben.Flights.Add(new FakePublicState.Flight { Id = "b" });
            else
                ben.Vessel = true;
            for (int i = 0; i < 4; i++)
                Round(store, all);
            // Cat cannot see a craft on Ben's pad either, and leaves him the site that he would get.
            Assert.Equal(new[] { 2, 2, hasSharedIt ? 1 : 3 }, Sites(all));
            Assert.Equal(1, screen.Count(m => m == "Ana has the same space center as you. You both keep it."));
            // Ana cannot see a craft on Ben's pad, only his flight.
            Assert.Equal(hasSharedIt ? 1 : 0, screen.Count(m => m == "Ben has the same space center as you. You both keep it."));
            Assert.Single(MovesTold());
        }

        [Fact]
        public void ASaveFromBeforeTheMove_OpensAtTheNewSite()
        {
            FakeSyncedStore store = NewFolder();
            RaceSimMachine[] both = JoinedAtOnce(store, 2);
            RaceSimMachine ben = both[1];
            ConfigNode before = ben.Mark;
            for (int i = 0; i < 3; i++)
                Round(store, both);
            Assert.Equal(1, ben.Site);
            int seq = RaceSim.Rival(both[0], Ben).Seq;

            ben.NewGame();
            ben.Mark = before;
            Round(store, both);
            Assert.Equal(1, ben.Site);
            Assert.Equal("2", before.GetValue(RaceLinkCodec.KeySiteSlot));
            Assert.Equal(seq, RaceSim.Rival(both[0], Ben).Seq);
            Assert.Single(MovesTold());
        }

        [Fact]
        public void AMoveThatCannotBeNoted_HasNotHappened()
        {
            FakeSyncedStore store = NewFolder();
            RaceSimMachine[] both = JoinedAtOnce(store, 2);
            RaceSimMachine ben = both[1];
            Round(store, both);
            Round(store, both.Take(1));
            screen.Clear();
            ben.Files.Files[RaceManifestCodec.LocalFileName] = Text(InMemoryRaceFolder.LocalCfg());
            ben.DiskIsFull = true;
            Round(store, new[] { ben });
            Assert.Empty(MovesTold());
            ben.DiskIsFull = false;
            Round(store, new[] { ben, ben });
            Assert.Single(MovesTold());
            Assert.Equal(1, ben.Site);
        }

        /// <summary>Each frame has a few files at most, and their number says how many frames it can take.</summary>
        [Fact]
        public void TheFirstShareOfALongRace_EndsAfterAsManyFramesAsItHasFiles()
        {
            FakeSyncedStore store = Folder();
            RaceSimMachine ana = new RaceSimMachine(store, "Ana", Ana, Eight), ben = new RaceSimMachine(store, "Ben", Ben, Eight);
            for (int i = 0; i < 200; i++)
                ana.Flights.Add(new FakePublicState.Flight { Id = "a" + i, Tree = "t" + i / 5 });
            ana.CopiesPerFrame = 4;
            // 400 files of flights, 40 of missions, the standing; and what is asked first.
            Assert.InRange(Scene(ana), 440 / 4, 441 / 4 + 8);
            store.RunUntilQuiet();
            Scene(ben);
            Assert.Equal(200, RaceSim.Rival(ben, Ana).Recordings.Count);
        }
    }
}
