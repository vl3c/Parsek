using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Parsek.Tests.Generators;
using Parsek.Tests.Race.Sim;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The rivals' files held against what a PC and the other players have seen of them (multiplayer R3E-19;
    /// design 6.1, 7.15, edge cases 3, 7b and 7c): what is refused, for how long, what is marked, and what a
    /// scene load finds of it in the cache alone. The exchange is the real one, over the folder that
    /// <see cref="RaceFolderBuilder"/> makes.
    /// </summary>
    [Collection("Sequential")]
    public class RaceSyncWitnessTests : IDisposable
    {
        private const string Pc = "pc", AnaCache = "rivals/p_111111/";
        private static readonly string Ana = InMemoryRaceFolder.PlayerId('1'), Bo = InMemoryRaceFolder.PlayerId('2');
        private static readonly DateTime Eight = RaceFolderBuilder.Utc("2026-12-23T20:00:00Z");
        private static readonly string AnaStandings = RacePaths.SharedStandings(Ana) + "/";

        private readonly List<string> logLines = new List<string>();
        private readonly FakeSyncedStore store = new FakeSyncedStore(SimSchedule.FromSeed(19));
        private readonly RaceFolderBuilder race = new RaceFolderBuilder();
        private readonly RacePlayerBuilder ana, bo;
        private readonly RaceSimMachine me;

        public RaceSyncWitnessTests()
        {
            ParsekLog.ResetTestOverrides();
            RecordingStore.ResetForTesting();
            EffectiveState.ResetCachesForTesting();
            RaceGate.Clear(out _);
            RaceFreeze.ResetForTesting();
            store.AddMachine(Pc);
            ana = race.Player("Ana");
            FliesAndShares(ana, 1);
            FliesAndShares(ana, 2);
            FliesAndShares(ana, 3);
            bo = race.Player("Bo");
            FliesAndShares(bo, 1);
            me = new RaceSimMachine(store, Pc, InMemoryRaceFolder.LocalPlayerId, Eight);
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
        }

        public void Dispose()
        {
            RaceFreeze.ResetForTesting();
            RaceGate.Clear(out _);
            RecordingStore.ResetForTesting();
            EffectiveState.ResetCachesForTesting();
            ParsekLog.ResetTestOverrides();
        }

        private static void FliesAndShares(RacePlayerBuilder player, int n)
        {
            player.Fly(RaceFolderBuilder.Flight(player.Look.DisplayName.ToLowerInvariant() + n, 100 * n, 100 * n + 20))
                .Share("2026-12-22T18:" + (30 + n) + ":00Z");
        }

        // ------------------------------------------------------------------ the folder and the game

        /// <summary>The shared folder holds what the builder says, and nothing else of the others.</summary>
        private void Deliver()
        {
            SortedDictionary<string, byte[]> files = race.Files();
            foreach (string path in store.CloudList("").Where(p => !p.Contains(me.PlayerId) && !files.ContainsKey(p)).ToArray())
                store.ForeignDelete(path);
            foreach (KeyValuePair<string, byte[]> file in files)
            {
                byte[] there;
                if (!store.TryReadCloud(file.Key, out there) || !there.SequenceEqual(file.Value))
                    store.ForeignEdit(file.Key, file.Value);
            }
            store.RunUntilQuiet();
        }

        /// <summary><see cref="SyncResult.IsArriving"/> of the last poll.</summary>
        private bool isArriving;

        private void Poll(int polls = 1, TimeSpan? apart = null)
        {
            for (int i = 0; i < polls; i++)
            {
                me.EnterScene();
                for (int frame = 0; me.Frame(); frame++)
                    Assert.True(frame < 1000, "it does not end");
                isArriving = me.Result.IsArriving;
                me.LeaveScene();
                me.Clock.AdvanceReal(apart ?? TimeSpan.FromMinutes(1));
                store.RunUntilQuiet();
            }
            Assert.DoesNotContain(logLines, l => l.Contains("[ERROR]"));
            AssertTheCacheAloneSaysTheSame();
        }

        /// <summary>Two scene loads with no shared folder at hand: still refused, the same mark, the last good one in effect.</summary>
        private void AssertTheCacheAloneSaysTheSame()
        {
            for (int load = 0; load < 2; load++)
            {
                foreach (RivalStandingVerdict loaded in RivalCache.ReadVerdicts(me.Files))
                {
                    RivalStandingVerdict now = me.VerdictOf(loaded.PlayerId).Value;
                    Assert.Equal(now.AppliedSeq, loaded.AppliedSeq);
                    Assert.Equal(now.Marks, loaded.Marks);
                    Assert.Equal(now.Shared != null ? StandingCodec.Digest(now.Shared) : null, loaded.Shared != null ? StandingCodec.Digest(loaded.Shared) : null);
                    if (now.Marks.Count > 0)
                        Assert.Equal(now.Outcome, loaded.Outcome);
                }
            }
        }

        /// <summary>The verdict, the number in effect and the marks.</summary>
        private string Said(string playerId)
        {
            RivalStandingVerdict v = me.VerdictOf(playerId).Value;
            Assert.All(v.Marks, m => Assert.StartsWith(WitnessLog.MarkPrefix, m));
            return v.Outcome + " " + v.AppliedSeq + string.Concat(v.Marks.Select(m => " " + m.Substring(WitnessLog.MarkPrefix.Length)));
        }

        private int Heard(string line)
        {
            return logLines.Count(l => l.Contains("[RaceSync] " + line));
        }

        private string Witness()
        {
            return Encoding.UTF8.GetString(me.Files.Files[AnaCache + RacePaths.WitnessFileName]).Replace("\r\n", "\n");
        }

        private string ProofOf(int seq)
        {
            byte[] bytes;
            Assert.True(store.TryReadCloud(AnaStandings + RaceFileNames.Standing(seq), out bytes));
            return RaceHash.Proof256(bytes);
        }

        /// <summary>Whose standings were asked for in the last scene, by number.</summary>
        private int[] Reread(string playerId)
        {
            string folder = RacePaths.SharedStandings(playerId) + "/";
            return me.Transport.AskedFor.Where(p => p.StartsWith(folder)).Select(p => int.Parse(p.Substring(folder.Length, 6))).ToArray();
        }

        // ------------------------------------------------------------------ the log

        [Fact]
        public void EveryStandingThatWasTaken_IsNotedOnce_WithItsProof()
        {
            Deliver();
            Poll();
            string seen = "SEEN_STANDING\n{{\n\tseq = {0}\n\tproof = {1}\n\tfirstSeenUtc = 2026-12-23T20:00:00Z\n}}\n";
            // The one before it was read to see whether the newest connects to it.
            Assert.Equal(string.Format(seen, 2, ProofOf(2)) + string.Format(seen, 3, ProofOf(3)), Witness());
            Assert.Equal("Applied 3", Said(Ana));

            int writes = me.Files.Writes.Count;
            Poll(2);
            me.NewGame();
            Poll(2);
            Assert.DoesNotContain(me.Files.Writes.Skip(writes), p => p.EndsWith(RacePaths.WitnessFileName));

            FliesAndShares(ana, 4);
            Deliver();
            writes = me.Files.Writes.Count;
            Poll();
            Assert.Equal("Applied 4", Said(Ana));
            Assert.Contains("seq = 4", Witness());
            Assert.Single(me.Files.Writes.Skip(writes), p => p == AnaCache + RacePaths.WitnessFileName);
        }

        /// <summary>A standing is not copied at every poll to see whether it is still the same.</summary>
        [Fact]
        public void WhatWasTaken_IsReadAgainOnceInAGame()
        {
            Deliver();
            Poll();
            me.NewGame();
            Poll();
            Assert.Equal(new[] { 3, 2 }, Reread(Ana));
            me.Transport.AskedFor.Clear();
            Poll(3);
            Assert.Empty(Reread(Ana));
        }

        // ------------------------------------------------------------------ a file that was changed after it was seen

        /// <summary>Edge cases 3 and 7b. The board goes by what was there before.</summary>
        [Theory]
        [InlineData("EditedNewest", "two-versions")]
        [InlineData("TwoMachines", "two-versions")]
        [InlineData("EditedUnproven", "changed")]
        [InlineData("HalfSynced", "changed")]
        [InlineData("EditedOlder", "two-versions")]
        [InlineData("DeletedLatest", "backwards")]
        public void AStandingThatIsOther_ThanTheOneThatWasSeen_IsNotTaken_UntilItIsRight(string faultName, string word)
        {
            Deliver();
            Poll();
            ana.With((RaceFault)Enum.Parse(typeof(RaceFault), faultName));
            Deliver();
            me.NewGame();
            // A sync program can do the same for a while.
            Poll(2);
            Assert.Equal("Applied 3", Said(Ana).Replace("KeptPrevious", "Applied"));
            Poll(2);
            Assert.Equal("KeptPrevious 3 " + word, Said(Ana));
            Assert.Equal(StandingCodec.Digest(ana.Newest), StandingCodec.Digest(me.VerdictOf(Ana).Value.Shared));
            Assert.Equal("Applied 1", Said(Bo));
            Assert.Equal(1, Heard("rival's standing refused: player=" + Ana + " seq=" + (faultName == "EditedOlder" ? 2 : 3) + " reason=" + word));
            Assert.Equal(word == "two-versions" ? 1 : 0, logLines.Count(l => l.Contains("the player may be playing on two computers")));

            // The next game knows it before it has asked anybody.
            me.NewGame();
            me.EnterScene();
            Assert.Equal("KeptPrevious 3 " + word, Said(Ana));
            me.LeaveScene();
            Poll(3);
            Assert.Equal("KeptPrevious 3 " + word, Said(Ana));

            ana.Repair();
            Deliver();
            Poll();
            Assert.Equal("Applied 3", Said(Ana));
            Assert.DoesNotContain("REFUSED", Witness());
            Assert.Equal(1, Heard("rival's mark cleared: player=" + Ana));
        }

        /// <summary>What comes and goes is a sync program at work.</summary>
        [Fact]
        public void OtherWrongBytesAtEachPoll_AreNoChange()
        {
            Deliver();
            Poll();
            me.NewGame();
            byte[] whole;
            Assert.True(store.TryReadCloud(AnaStandings + "000003.pstd", out whole));
            for (int length = 100; length < 700; length += 100)
            {
                store.ForeignEdit(AnaStandings + "000003.pstd", whole.Take(length).ToArray());
                store.RunUntilQuiet();
                Poll();
            }
            Assert.Equal("Applied 3", Said(Ana));
            Assert.Equal(0, Heard("rival's standing refused"));
        }

        /// <summary>
        /// A standing says all there is, so the next good one is in effect whatever is wrong before it. A file that
        /// still is other than it was seen keeps its mark.
        /// </summary>
        [Theory]
        [InlineData("EditedNewest", "KeptPrevious 4 two-versions")]
        [InlineData("DeletedLatest", "Applied 4")]
        [InlineData("DamagedTree", "Applied 4")]
        public void ALaterGoodStanding_IsInEffect(string faultName, string said)
        {
            Deliver();
            Poll();
            var fault = (RaceFault)Enum.Parse(typeof(RaceFault), faultName);
            if (fault == RaceFault.DamagedTree)
                me.Files.Files.Keys.Where(p => p.Contains("/payload/trees/tree-ana3")).ToList().ForEach(p => me.Files.Files.Remove(p));
            ana.With(fault);
            Deliver();
            me.NewGame();
            Poll(4);
            Assert.EndsWith(faultName == "EditedNewest" ? " two-versions" : faultName == "DeletedLatest" ? " backwards" : " changed", Said(Ana));
            ana.Repair();
            FliesAndShares(ana, 4);
            SortedDictionary<string, byte[]> files = race.Files();
            foreach (KeyValuePair<string, byte[]> file in files.Where(f => !f.Key.EndsWith("000003.pstd")))
                store.ForeignEdit(file.Key, file.Value);
            store.RunUntilQuiet();
            Poll();
            Assert.Equal(said, Said(Ana));
            Assert.Equal(said.StartsWith("Kept"), Witness().Contains("REFUSED"));
        }

        /// <summary>Two things that go wrong in one poll are still one poll.</summary>
        [Fact]
        public void APollThatGoesThroughTheStandingsTwice_CountsOnce()
        {
            Deliver();
            Poll();
            me.NewGame();
            // The flight of the one that will be in effect is bad, here and there.
            string tree = me.Files.Files.Keys.Single(p => p.Contains("/payload/trees/tree-ana2."));
            me.Files.Files.Remove(tree);
            store.ForeignEdit(tree.Replace(AnaCache, "players/" + Ana + "/"), new byte[] { 1 });
            store.RunUntilQuiet();
            Poll();
            // One poll later the newest goes, and with it this PC's copy.
            store.ForeignDelete(AnaStandings + "000003.pstd");
            me.Files.Files.Remove(AnaCache + "standings/000003.pstd");
            store.RunUntilQuiet();
            Poll(2);
            Assert.Equal("KeptPrevious 1 changed", Said(Ana));
            Poll();
            Assert.Equal("KeptPrevious 1 changed backwards", Said(Ana));
        }

        /// <summary>What a scene found is kept when it ends early, and a rewatch writes nothing of it.</summary>
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void ASceneThatEndsEarly_KeepsWhatItSaw_ButNotInARewatch(bool isRewatch)
        {
            bool rewatching = false;
            RaceFreeze.Install(() => rewatching);
            Deliver();
            me.CopiesPerFrame = 1;
            me.EnterScene();
            for (int frame = 0; me.VerdictOf(Ana)?.AppliedSeq != 3; frame++)
                Assert.True(frame < 200 && me.Frame(), "nothing came");
            string log = AnaCache + RacePaths.WitnessFileName;
            Assert.False(me.Files.Files.ContainsKey(log));
            rewatching = isRewatch;
            int writes = me.Files.Writes.Count;
            me.LeaveScene();
            Assert.Equal(!isRewatch, me.Files.Files.ContainsKey(log));
            if (isRewatch)
                Assert.Equal(writes, me.Files.Writes.Count);
        }

        // ------------------------------------------------------------------ a standing that is gone

        /// <summary>Its owner took it away, and what is new in the one after it is all there is.</summary>
        [Fact]
        public void AnOlderOneThatIsGone_IsAnIncompleteHistory_AndNoMark()
        {
            ana.With(RaceFault.PrunedMiddle);
            Deliver();
            Poll(4);
            Assert.Equal("Applied 3", Said(Ana));
            Assert.Equal(1, Heard("rival's history is incomplete: player=" + Ana + " seq=3 reason=no-standing:2"));
        }

        [Fact]
        public void AnOlderOneThatWasSeen_CanGo_WithoutAWord()
        {
            Deliver();
            Poll();
            ana.With(RaceFault.PrunedMiddle);
            Deliver();
            me.NewGame();
            Poll(4);
            Assert.Equal("Applied 3", Said(Ana));
            Assert.Equal(0, Heard("rival's history"));
        }

        /// <summary>A folder that is not there, or was not read, says nothing of what was in it (edge case 5).</summary>
        [Theory]
        [InlineData("offline")]
        [InlineData("io:standings")]
        [InlineData("io:players")]
        [InlineData("no-folder")]
        [InlineData("on-its-way")]
        public void WhatIsNotThere_IsNoneThatWentBackwards_WhenNobodyKnows(string why)
        {
            Deliver();
            Poll();
            me.NewGame();
            store.ForeignDelete(AnaStandings + "000003.pstd");
            if (why == "offline")
                me.FolderIsAway = true;
            else if (why.StartsWith("io:"))
                me.SharedFileHeld = why == "io:players" ? "players" : RacePaths.SharedStandings(Ana);
            else if (why == "no-folder")
                store.CloudList("players/" + Ana).ToList().ForEach(p => store.ForeignDelete(p));
            else
            {
                FliesAndShares(ana, 4);
                byte[] next = race.Files()[AnaStandings + "000004.pstd"];
                store.ForeignEdit(AnaStandings + "000004.pstd", next.Take(300).ToArray());
            }
            store.RunUntilQuiet();
            Poll(5);
            Assert.EndsWith(" 3", Said(Ana));
            Assert.Equal(0, Heard("rival's standing refused"));

            // Known again, it does count.
            if (why == "no-folder" || why == "on-its-way")
                return;
            me.FolderIsAway = false;
            me.SharedFileHeld = null;
            Poll(3);
            Assert.Equal("KeptPrevious 3 backwards", Said(Ana));
        }

        // ------------------------------------------------------------------ a chain that does not connect

        /// <summary>
        /// Who saw neither of the two cannot tell which was changed, so neither is in effect. The one before them is.
        /// </summary>
        [Theory]
        [InlineData("put back")]
        [InlineData("taken away")]
        public void AChainThatDoesNotConnect_IsRefused_UntilTheOlderFileIsRightOrGone(string then)
        {
            ana.With(RaceFault.EditedOlder);
            Deliver();
            Poll(2);
            // It counts at once: the older file can be kept online for minutes.
            Assert.Equal("Applied 3", Said(Ana));
            Poll();
            Assert.Equal("KeptPrevious 1 chain", Said(Ana));
            Assert.Equal(1, Heard("rival's standing withdrawn: player=" + Ana + " seq=3 file=000002.pstd reason=chain"));
            Assert.Contains("\tfile = 000002.pstd\n\tfileProof = ", Witness());
            me.NewGame();
            Poll(3);
            Assert.Equal("KeptPrevious 1 chain", Said(Ana));

            ana.Repair();
            if (then == "taken away")
                ana.With(RaceFault.PrunedMiddle);
            Deliver();
            Poll();
            Assert.Equal("Applied 3", Said(Ana));
            Assert.DoesNotContain("REFUSED", Witness());
            Assert.Equal(1, Heard("rival's file is right again: player=" + Ana + " seq=3 file=000002.pstd"));
        }

        [Fact]
        public void AStandingThatContradictsOneThatWasSeen_IsRefusedAtOnce()
        {
            // First without the third.
            ana.With(RaceFault.DeletedLatest);
            Deliver();
            Poll();
            Assert.Equal("Applied 2", Said(Ana));
            ana.Repair().With(RaceFault.BrokenChain);
            Deliver();
            Poll();
            Assert.Equal("KeptPrevious 2 chain", Said(Ana));
            Assert.Equal(1, Heard("rival's standing refused: player=" + Ana + " seq=3 reason=chain"));
            me.NewGame();
            Poll(4);
            Assert.Equal("KeptPrevious 2 chain", Said(Ana));
            ana.Repair();
            Deliver();
            Poll();
            Assert.Equal("Applied 3", Said(Ana));
        }

        // ------------------------------------------------------------------ a flight's file

        [Fact]
        public void ATreeFileThatIsBadAtThreePolls_WithdrawsItsStanding_InEveryGame_UntilItIsRepaired()
        {
            ana.With(RaceFault.DamagedTree);
            Deliver();
            Poll(2);
            Assert.Equal("Applied 3", Said(Ana));
            byte[] withdrawn = me.Files.Files[AnaCache + "standings/000003.pstd"];
            Poll();
            Assert.Equal("KeptPrevious 2 changed", Said(Ana));
            // The game ended, or the disk was locked, before the copy was gone.
            Assert.False(me.Files.Files.ContainsKey(AnaCache + "standings/000003.pstd"));
            me.Files.Files[AnaCache + "standings/000003.pstd"] = withdrawn;
            me.NewGame();
            Poll();
            Assert.Equal("KeptPrevious 2 changed", Said(Ana));
            Assert.Matches("REFUSED\n{\n\tseq = 3\n\tproof = [0-9a-f]{64}\n\treason = files-changed:changed\n\tfile = tree-ana3\\.[0-9a-f]{16}\\.cfg\n\tfileProof = [0-9a-f]{64}\n\tfirstRefusedUtc = 2026-12-23T20:02:00Z\n}\n",
                Witness());
            ana.Repair();
            Deliver();
            Poll();
            Assert.Equal("Applied 3", Said(Ana));
            Assert.DoesNotContain("REFUSED", Witness());
        }

        // catches: the mark of an older share hiding that the newest one is still coming.
        [Fact]
        public void AfterARefusedShare_TheNextOneIsStillSaidToArrive()
        {
            ana.With(RaceFault.DamagedTree);
            Deliver();
            Poll(3);
            Assert.Equal("KeptPrevious 2 changed", Said(Ana));
            Assert.False(isArriving);
            // The builder repairs the bad file; the folder keeps it.
            ana.Repair();
            FliesAndShares(ana, 4);
            foreach (KeyValuePair<string, byte[]> file in race.Files().Where(f => f.Key.Contains("ana4") || f.Key.EndsWith("000004.pstd")))
                store.ForeignEdit(file.Key, file.Key.EndsWith(".pstd") ? file.Value.Take(file.Value.Length / 2).ToArray() : file.Value);
            store.RunUntilQuiet();
            Poll();
            Assert.Equal("KeptPrevious 2 changed", Said(Ana));
            Assert.True(isArriving);
        }

        /// <summary>A file in the shared folder that <paramref name="part"/> is in the name of gets one wrong byte.</summary>
        private void Spoil(string part)
        {
            store.ForeignEdit(race.Files().Keys.Single(p => p.Contains(part)), new byte[] { 1 });
            store.RunUntilQuiet();
        }

        /// <summary>A later standing names the older flights too, so it does not make up for a file of theirs.</summary>
        [Fact]
        public void ALaterStandingWithTheSameBadFile_IsNotTaken_NorDoesTheOlderOneComeBack()
        {
            Deliver();
            Spoil("tree-ana3.");
            Poll(4);
            Assert.Equal("KeptPrevious 2 changed", Said(Ana));
            for (int next = 4; next <= 5; next++)
            {
                FliesAndShares(ana, next);
                Deliver();
                Spoil("tree-ana3.");
                Poll();
                Assert.Equal("KeptPrevious 2 changed", Said(Ana));
                me.NewGame();
                Poll();
                Assert.Equal("KeptPrevious 2 changed", Said(Ana));
            }
            Assert.Equal(0, Heard("rival's standing applied: player=" + Ana + " seq=4"));
            Deliver();
            Poll();
            Assert.Equal("Applied 5", Said(Ana));
            Assert.DoesNotContain("REFUSED", Witness());
        }

        /// <summary>
        /// Somebody edits a proof in a standing that nobody has seen yet: its tree's, or in the tree file that of a
        /// flight. The file itself is right, and no other standing is refused for it.
        /// </summary>
        [Theory]
        [InlineData(false, false)]
        [InlineData(false, true)]
        [InlineData(true, false)]
        [InlineData(true, true)]
        public void AWrongProof_IsHeldAgainstNoOtherStanding(bool ofAFlight, bool putBackFirst)
        {
            Deliver();
            Poll();
            FliesAndShares(ana, 4);
            Deliver();
            string path = AnaStandings + "000004.pstd";
            string treePath = race.Files().Keys.Single(p => p.Contains("/payload/trees/tree-ana4."));
            byte[] edited = null, editedTree = null;
            Action edit = () =>
            {
                store.ForeignEdit(path, edited);
                if (editedTree != null)
                    store.ForeignEdit(treePath, editedTree);
                store.RunUntilQuiet();
            };
            byte[] bytes;
            Standing fourth = null;
            Assert.True(store.TryReadCloud(path, out bytes) && StandingCodec.TryRead(bytes, out fourth, out _));
            int at = fourth.Trees.FindIndex(t => t.Id == "tree-ana4");
            StandingTree tree = fourth.Trees[at];
            tree.Proof = RaceHash.Proof256(new byte[] { 9 });
            if (ofAFlight)
            {
                Assert.True(store.TryReadCloud(treePath, out bytes));
                string text = Encoding.UTF8.GetString(bytes);
                string proof = System.Text.RegularExpressions.Regex.Match(text, "prec = ([0-9a-f]{64})").Groups[1].Value;
                Assert.Equal(64, proof.Length);
                editedTree = Encoding.UTF8.GetBytes(text.Replace(proof, tree.Proof));
                tree.Proof = RaceHash.Proof256(editedTree);
            }
            fourth.Trees[at] = tree;
            edited = StandingCodec.Write(fourth, 1);
            edit();
            Poll(5);
            Assert.Equal("KeptPrevious 3 changed", Said(Ana));
            // The one right after it says that the fourth was another one than was seen here.
            for (int next = 5; next <= 6; next++)
            {
                FliesAndShares(ana, next);
                Deliver();
                if (!putBackFirst)
                    edit();
                Poll(5);
            }
            Assert.Equal(ofAFlight && !putBackFirst ? "KeptPrevious 3 changed chain" : "Applied 6", Said(Ana));
            Deliver();
            Poll(2);
            Assert.Equal("Applied 6", Said(Ana));
            me.NewGame();
            Poll();
            Assert.Equal("Applied 6", Said(Ana));
            Assert.DoesNotContain("REFUSED", Witness());
        }

        /// <summary>What a flight's file must be is known by its tree file, also when that one came later than the refusal.</summary>
        [Fact]
        public void ALaterStandingWithTheSameBadFlight_IsNotTaken_WhenItsTreeFileIsNotHere()
        {
            string flight = race.Files().Keys.First(p => p.Contains("/payload/ana3.") && p.EndsWith(RaceFileNames.TrajectorySuffix));
            Deliver();
            Spoil(flight);
            Poll(5);
            Assert.Equal("KeptPrevious 2 changed", Said(Ana));
            me.Files.Files.Keys.Where(p => p.Contains("tree-ana3.")).ToList().ForEach(p => me.Files.Files.Remove(p));
            FliesAndShares(ana, 4);
            Deliver();
            Spoil(flight);
            for (int poll = 0; poll < 5; poll++)
            {
                Poll();
                Assert.Equal("KeptPrevious 2 changed", Said(Ana));
            }
            Assert.Equal(0, Heard("rival's standing applied: player=" + Ana + " seq=4"));
            Deliver();
            Poll(2);
            Assert.Equal("Applied 4", Said(Ana));
        }

        /// <summary>A bad file that takes a standing out of effect takes no other flight's files with it.</summary>
        [Theory]
        [InlineData("tree-ana1.", 1)]
        [InlineData("tree-ana1.", 3)]
        [InlineData("tree-ana3.", 2)]
        public void WhenTheBadFileIsRepaired_EveryFlightsFilesArrive_InTheSameGame(string part, int more)
        {
            Deliver();
            Spoil(part);
            Poll(2);
            for (int next = 4; next < 4 + more; next++)
                FliesAndShares(ana, next);
            Deliver();
            Spoil(part);
            Poll(3);
            Deliver();
            Poll(4);
            RivalStandingVerdict verdict = me.VerdictOf(Ana).Value;
            Assert.Equal("Applied " + (3 + more), Said(Ana));
            Assert.Equal(3 * (3 + more), verdict.FilesTotal);
            Assert.Equal(verdict.FilesTotal, verdict.FilesDone);
        }

        /// <summary>A standing with an edited proof is looked at in every poll, and takes no file from the one in effect.</summary>
        [Fact]
        public void AWrongProofOfAnOlderFlight_TakesNoFile_FromTheStandingInEffect()
        {
            Deliver();
            Poll();
            FliesAndShares(ana, 4);
            Deliver();
            byte[] bytes;
            Standing fourth = null;
            Assert.True(store.TryReadCloud(AnaStandings + "000004.pstd", out bytes) && StandingCodec.TryRead(bytes, out fourth, out _));
            int at = fourth.Trees.FindIndex(t => t.Id == "tree-ana2");
            StandingTree tree = fourth.Trees[at];
            tree.Proof = RaceHash.Proof256(new byte[] { 9 });
            fourth.Trees[at] = tree;
            store.ForeignEdit(AnaStandings + "000004.pstd", StandingCodec.Write(fourth, 1));
            store.RunUntilQuiet();
            Poll(5);
            me.NewGame();
            for (int poll = 0; poll < 3; poll++)
            {
                Poll();
                RivalStandingVerdict verdict = me.VerdictOf(Ana).Value;
                Assert.Equal("KeptPrevious 3 changed", Said(Ana));
                Assert.Equal(verdict.FilesTotal, verdict.FilesDone);
            }
            Spoil("tree-ana2.");
            me.Files.Files.Remove(me.Files.Files.Keys.Single(p => p.Contains("/trees/tree-ana2.")));
            me.NewGame();
            Poll(5);
            Assert.Equal("KeptPrevious 1 changed", Said(Ana));
        }

        /// <summary>One that comes together with the repaired file does not wait for another poll.</summary>
        [Fact]
        public void ALaterStandingThatComesWithTheRepair_IsTakenAtOnce()
        {
            Deliver();
            Spoil("tree-ana3.");
            Poll(4);
            FliesAndShares(ana, 4);
            Deliver();
            Poll();
            Assert.Equal("Applied 4", Said(Ana));
            Assert.DoesNotContain("REFUSED", Witness());
        }

        /// <summary>A mark that stays, here of an older standing that somebody edited, takes no other one's turn.</summary>
        [Fact]
        public void ARefusedStanding_HasItsTurnAgain_WhileAnotherMarkStays()
        {
            Deliver();
            Poll();
            FliesAndShares(ana, 4);
            Deliver();
            string edited = AnaStandings + "000003.pstd";
            byte[] other = StandingCodec.WithProof(Encoding.UTF8.GetBytes(EditedText(edited)));
            store.ForeignEdit(edited, other);
            store.RunUntilQuiet();
            me.NewGame();
            Poll(3);
            Assert.Equal("KeptPrevious 4 two-versions", Said(Ana));
            FliesAndShares(ana, 5);
            Deliver();
            store.ForeignEdit(edited, other);
            Spoil("tree-ana5.");
            Poll(5);
            Assert.Equal("KeptPrevious 4 two-versions changed", Said(Ana));
            Deliver();
            store.ForeignEdit(edited, other);
            store.RunUntilQuiet();
            Poll();
            Assert.Equal("Applied 5", Said(Ana));
        }

        private string EditedText(string standing)
        {
            byte[] bytes;
            Assert.True(store.TryReadCloud(standing, out bytes));
            string text = Encoding.UTF8.GetString(bytes);
            Assert.Contains("T18:33:00Z", text);
            return text.Substring(0, text.IndexOf(StandingCodec.ProofLinePrefix)).Replace("T18:33:00Z", "T18:33:30Z");
        }

        /// <summary>The standing was moved into the cache, and the game ended before the log was written.</summary>
        [Theory]
        [InlineData("tree-ana3.")]
        [InlineData("000003.pstd")]
        public void AGameThatEndsBeforeTheLogIsWritten_LeavesNoMarkBehind(string part)
        {
            Deliver();
            Poll();
            me.NewGame();
            me.Files.Files.Keys.Where(p => p.Contains(part) && p.Contains("/trees/")).ToList().ForEach(p => me.Files.Files.Remove(p));
            Spoil(part);
            Poll(4);
            string log = AnaCache + RacePaths.WitnessFileName;
            byte[] before = me.Files.Files[log];
            Assert.Contains("REFUSED", Witness());
            FliesAndShares(ana, 4);
            Deliver();
            Poll();
            Assert.Equal("Applied 4", Said(Ana));
            me.Files.Files[log] = before;
            me.NewGame();
            Poll();
            Assert.Equal("Applied 4", Said(Ana));
            Assert.DoesNotContain("REFUSED", Witness());
        }

        /// <summary>Each scene begins with a poll, and a sync program needs its time however quickly the player goes about.</summary>
        [Theory]
        [InlineData("tree-ana3.")]
        [InlineData("000003.pstd")]
        public void ManyPollsInAMoment_AreNoReasonToMarkAnybody(string part)
        {
            Deliver();
            if (part.EndsWith(".pstd"))
                Poll();
            Spoil(part);
            me.NewGame();
            Poll(8, TimeSpan.FromSeconds(5));
            Assert.Equal("Applied 3", Said(Ana));
            Poll(3);
            Assert.Equal(part.EndsWith(".pstd") ? "KeptPrevious 3 changed" : "KeptPrevious 2 changed", Said(Ana));
        }

        // ------------------------------------------------------------------ the standing's own bytes

        /// <summary>Written again with the same bytes, it is the same file.</summary>
        [Fact]
        public void AStandingWithABadStamp_StaysRefused_HoweverOftenItIsWritten()
        {
            Deliver();
            string path = AnaStandings + "000003.pstd";
            byte[] good;
            Assert.True(store.TryReadCloud(path, out good));
            string text = Encoding.UTF8.GetString(good);
            byte[] bad = StandingCodec.WithProof(Encoding.UTF8.GetBytes(text.Substring(0, text.IndexOf(StandingCodec.ProofLinePrefix))
                .Replace("exportedRealTime = 2026-12-22T18:33:00Z", "exportedRealTime = tomorrow")));
            for (int game = 0; game < 3; game++)
            {
                store.ForeignEdit(path, bad);
                store.RunUntilQuiet();
                me.NewGame();
                Poll(2);
                Assert.Equal("KeptPrevious 2 bad-value:exportedRealTime", Said(Ana));
            }
            Assert.Equal(1, Heard("rival's standing refused: player=" + Ana + " seq=3 reason=bad-value:exportedRealTime"));
            // Other bytes under the number are judged anew.
            store.ForeignEdit(path, good);
            store.RunUntilQuiet();
            Poll();
            Assert.Equal("Applied 3", Said(Ana));
        }

        /// <summary>However many a folder is filled with, a poll looks at a few of them, and each has its turn.</summary>
        [Fact]
        public void ManyRefusedStandings_AreLookedAtAgain_AFewAtAPoll()
        {
            Deliver();
            byte[] third;
            Assert.True(store.TryReadCloud(AnaStandings + "000003.pstd", out third));
            for (int seq = 11; seq <= 20; seq++)
                store.ForeignEdit(AnaStandings + RaceFileNames.Standing(seq), third);
            store.RunUntilQuiet();
            Poll();
            Assert.Equal("KeptPrevious 3 other-seq", Said(Ana));
            var turns = new List<int>();
            for (int poll = 0; poll < 3; poll++)
            {
                me.Transport.AskedFor.Clear();
                Poll();
                Assert.InRange(Reread(Ana).Length, 1, RivalImport.MaxRereads);
                turns.AddRange(Reread(Ana));
            }
            Assert.Equal(Enumerable.Range(11, 10), turns.OrderBy(s => s));
        }

        /// <summary>The same for those that were seen: this PC lost its copies, and every shared file is another one now.</summary>
        [Fact]
        public void ManySeenStandingsThatWereChanged_AreLookedAtAgain_AFewAtAPoll()
        {
            Deliver();
            Poll();
            for (int n = 4; n <= 14; n++)
            {
                FliesAndShares(ana, n);
                Deliver();
                Poll();
            }
            for (int seq = 2; seq <= 14; seq++)
            {
                byte[] bytes;
                Standing standing = null;
                Assert.True(store.TryReadCloud(AnaStandings + RaceFileNames.Standing(seq), out bytes) && StandingCodec.TryRead(bytes, out standing, out _));
                standing.ShareNote = "changed";
                store.ForeignEdit(AnaStandings + RaceFileNames.Standing(seq), StandingCodec.Write(standing, 1));
                me.Files.Files.Remove(AnaCache + "standings/" + RaceFileNames.Standing(seq));
            }
            store.RunUntilQuiet();
            me.NewGame();
            Poll(3);
            Assert.Equal("KeptPrevious 1 two-versions", Said(Ana));
            for (int poll = 0; poll < 3; poll++)
            {
                me.Transport.AskedFor.Clear();
                Poll();
                Assert.InRange(Reread(Ana).Length, 1, 2 * RivalImport.MaxRereads);
            }
        }

        // ------------------------------------------------------------------ receipts

        /// <summary>What a player says to have seen is what was in effect before the scene's import.</summary>
        [Fact]
        public void TheOwnStanding_SaysWhatWasSeenBeforeIt_AndSeeingAloneSharesNothing()
        {
            me.Flights.Add(new FakePublicState.Flight { Id = "m1" });
            Deliver();
            Poll();
            // The flight was flown before anything of the others was here.
            Assert.Empty(OwnMirror.Scan(me.Files, me.PlayerId).Latest.Seen);
            FliesAndShares(ana, 4);
            Deliver();
            Poll(2);
            Assert.Equal(1, OwnMirror.Scan(me.Files, me.PlayerId).HighestSeq);

            FliesAndShares(ana, 5);
            Deliver();
            me.Flights.Add(new FakePublicState.Flight { Id = "m2", Tree = "t2" });
            me.NewGame();
            Poll();
            Assert.Equal("Applied 5", Said(Ana));
            Standing own = OwnMirror.Scan(me.Files, me.PlayerId).Latest;
            Assert.Equal(new[] { Ana + " 4", Bo + " 1" }, own.Seen.Select(s => s.Key + " " + s.Value));
            Assert.Equal(ProofOf(4), own.SeenProofs[Ana]);
            Assert.Contains("SEEN\n\t{\n\t\tRIVAL\n\t\t{\n\t\t\tplayerId = " + Ana + "\n\t\t\tseq = 4\n\t\t\thash = " + ProofOf(4) + "\n\t\t}\n",
                Encoding.UTF8.GetString(me.Files.Files[RacePaths.OwnStanding(2)]));
        }

        /// <summary>
        /// Who never saw the real file takes the changed one, shows who says otherwise, and takes the real one when
        /// it is back. By then the boards agree (design 15.12).
        /// </summary>
        [Fact]
        public void AMachineThatNeverSawTheRealFile_ShowsTheDisagreement_AndAgreesAfterTheHeal()
        {
            Deliver();
            string real = ProofOf(3);
            bo.Says(s => { s.Seen[Ana] = 3; s.SeenProofs[Ana] = real; });
            ana.With(RaceFault.EditedNewest);
            Deliver();
            for (int game = 0; game < 2; game++)
            {
                Poll();
                Assert.Equal("Applied 3", Said(Ana));
                Assert.NotEqual(StandingCodec.Digest(ana.Newest), StandingCodec.Digest(me.VerdictOf(Ana).Value.Shared));
                Assert.Equal(new[] { Bo + " " + Ana + " 3" }, me.VerdictOf(Bo).Value.Disagreements);
                Assert.Empty(me.VerdictOf(Ana).Value.Disagreements);
                Assert.Equal(1 + game, Heard("receipt disagrees: player=" + Bo + " saw another standing of=" + Ana + " seq=3"));
                Assert.Equal("Applied 1", Said(Bo));
                me.NewGame();
            }
            // A cache that is made anew finds the same.
            me.Files.Files.Keys.Where(p => p.StartsWith("rivals/")).ToList().ForEach(p => me.Files.Files.Remove(p));
            Poll();
            Assert.Single(me.VerdictOf(Bo).Value.Disagreements);

            ana.Repair();
            Deliver();
            Poll(3);
            Assert.Equal("Applied 3", Said(Ana));
            Assert.Equal(StandingCodec.Digest(ana.Newest), StandingCodec.Digest(me.VerdictOf(Ana).Value.Shared));
            Poll();
            Assert.Empty(me.VerdictOf(Bo).Value.Disagreements);
            Assert.Equal(0, Heard("rival's standing refused"));
        }

        /// <summary>The real one is back under a later one: what "no retakes" reads of it is what its owner wrote.</summary>
        [Fact]
        public void TheRealFile_TakesThePlaceOfTheChangedOne_AlsoForTheDates()
        {
            me.Race = race.Manifest;
            me.Race.NoRetakes = true;
            ana.Fly(RaceFolderBuilder.Flight("ana4", 400, 420)).Reaches("Kerbin/Orbit", 410, "ana4").Share("2026-12-22T18:34:00Z");
            Deliver();
            string real = ProofOf(4);
            bo.Says(s => { s.Seen[Ana] = 4; s.SeenProofs[Ana] = real; });
            ana.With(RaceFault.EditedNewest);
            Deliver();
            Poll();
            Assert.Equal("Applied 4", Said(Ana));
            Assert.NotEqual(real, RaceHash.Proof256(me.Files.Files[AnaCache + "standings/000004.pstd"]));

            ana.Repair();
            FliesAndShares(ana, 5);
            Deliver();
            Poll(3);
            Assert.Equal("Applied 5", Said(Ana));
            Assert.Equal(4, me.VerdictOf(Ana).Value.Shared.Milestones.Single().Since);
            Assert.Equal(real, RaceHash.Proof256(me.Files.Files[AnaCache + "standings/000004.pstd"]));
            Assert.Equal(4, me.VerdictOf(Ana).Value.Kept(4).Seq);
        }

        /// <summary>Somebody who changes a file can write his own receipt to it. He moves nobody who saw the real one.</summary>
        [Fact]
        public void AReceiptThatFitsAChangedFile_DoesNotMoveWhoSawTheRealOne()
        {
            Deliver();
            Poll();
            ana.With(RaceFault.EditedNewest);
            Deliver();
            string changed = ProofOf(3);
            FliesAndShares(bo, 2);
            bo.Says(s => { s.Seen[Ana] = 3; s.SeenProofs[Ana] = changed; });
            Deliver();
            me.NewGame();
            Poll(5);
            Assert.Equal("KeptPrevious 3 two-versions", Said(Ana));
            Assert.Equal(StandingCodec.Digest(ana.Newest), StandingCodec.Digest(me.VerdictOf(Ana).Value.Shared));
            Assert.Equal(new[] { Bo + " " + Ana + " 3" }, me.VerdictOf(Bo).Value.Disagreements);
        }

        /// <summary>Of this player's own standings, and of a third player's: only a known one can be contradicted.</summary>
        [Fact]
        public void AReceiptOfWhatIsNotKnownHere_ContradictsNothing()
        {
            me.Flights.Add(new FakePublicState.Flight { Id = "m1" });
            Deliver();
            Poll();
            string mine = OwnMirror.Scan(me.Files, me.PlayerId).Standings[1], other = RaceHash.Proof256(new byte[] { 1 });
            var cases = new[]
            {
                new { Of = me.PlayerId, Seq = 1, Proof = mine, Says = "" },
                new { Of = me.PlayerId, Seq = 1, Proof = other, Says = Bo + " " + me.PlayerId + " 1" },
                new { Of = me.PlayerId, Seq = 7, Proof = other, Says = "" },
                new { Of = Ana, Seq = 1, Proof = other, Says = "" },
                new { Of = Ana, Seq = 3, Proof = ProofOf(3), Says = "" },
                new { Of = InMemoryRaceFolder.PlayerId('8'), Seq = 1, Proof = other, Says = "" },
            };
            int n = 1;
            foreach (var c in cases)
            {
                FliesAndShares(bo, ++n);
                bo.Says(s => { s.Seen[c.Of] = c.Seq; s.SeenProofs[c.Of] = c.Proof; });
                Deliver();
                Poll();
                Assert.Equal("Applied " + n, Said(Bo));
                Assert.Equal(c.Says, string.Join(";", me.VerdictOf(Bo).Value.Disagreements));
            }
            Assert.Equal("Applied 3", Said(Ana));
        }

        // ------------------------------------------------------------------ the file

        [Fact]
        public void ADamagedLog_IsBegunAnew_FromWhatTheCacheHolds()
        {
            Deliver();
            Poll(1, TimeSpan.Zero);
            string whole = Witness();
            foreach (string damaged in new[] { "", "SEEN_STANDING\n{\n", whole.Replace("seq = 3", "seq = -3"), "REFUSED\n{\n\tseq = 3\n\tproof = no\n\treason = x\n}\n" })
            {
                me.Files.With(AnaCache + RacePaths.WitnessFileName, damaged);
                me.NewGame();
                logLines.Clear();
                Poll(1, TimeSpan.Zero);
                Assert.Equal("Applied 3", Said(Ana));
                Assert.Equal(1, Heard("rival's witness log not used: player=" + Ana));
                Assert.Equal(whole, Witness());
            }
        }

        /// <summary>Another program holds it for a moment: what it says is not lost by that, and neither is it passed over.</summary>
        [Fact]
        public void ALogThatCannotBeRead_IsWaitedFor()
        {
            Deliver();
            Poll();
            ana.With(RaceFault.EditedNewest);
            Deliver();
            me.NewGame();
            Poll(3);
            string whole = Witness();
            me.Files.FailReadOf = AnaCache + RacePaths.WitnessFileName;
            for (int scene = 0; scene < 2; scene++)
            {
                me.NewGame();
                me.EnterScene();
                while (me.Frame()) { }
                me.LeaveScene();
                Assert.Equal(whole, Witness());
                // Without the log, the changed file would come in the place of a copy that is gone.
                me.Files.Files.Remove(AnaCache + "standings/000003.pstd");
            }
            Assert.False(me.Files.Files.ContainsKey(AnaCache + "standings/000003.pstd"));
            me.Files.FailReadOf = null;
            Poll();
            Assert.Equal("KeptPrevious 2 two-versions", Said(Ana));
        }

        [Fact]
        public void TheLog_ReadsBack_AndAFullOneKeepsTheHighestNumbers()
        {
            var log = new WitnessLog();
            string proof = RaceHash.Proof256(new byte[] { 1 }), other = RaceHash.Proof256(new byte[] { 2 });
            for (int seq = 1; seq <= WitnessLog.MaxRows + 5; seq++)
            {
                log.See(seq, new SeenStanding { Proof = proof, OtherProof = seq % 2 == 0 ? other : null, FirstSeenUtc = Eight });
                log.Refused[seq] = new RefusedStanding
                {
                    Seq = seq, Proof = proof, Reason = WitnessLog.Mark("x"), File = seq % 2 == 0 ? "000001.pstd" : null,
                    FileProof = seq % 2 == 0 ? other : null, FirstRefusedUtc = Eight,
                };
            }
            byte[] bytes;
            string reason;
            Assert.True(RaceCfgText.TryFormat(log.Write(), StandingCodec.MaxBytes, StandingCodec.MaxLines, out bytes, out reason), reason);
            ConfigNode node;
            int badRows;
            Assert.True(RaceCfgText.TryParse(bytes, StandingCodec.MaxLines, out node, out reason), reason);
            WitnessLog back = WitnessLog.Read(node, out badRows);
            Assert.Equal(0, badRows);
            Assert.Equal(Enumerable.Range(6, WitnessLog.MaxRows), back.Seen.Keys);
            Assert.Equal(Enumerable.Range(6, WitnessLog.MaxRows), back.Refused.Keys);
            Assert.Equal(WitnessLog.MaxRows + 5, back.Highest);
            Assert.Equal(other, back.Seen[6].OtherProof);
            Assert.Null(back.Seen[7].OtherProof);
            Assert.Equal("000001.pstd", back.RefusalOf(6).File);
            Assert.Equal(other, back.RefusalOf(6).FileProof);
            Assert.Null(back.RefusalOf(7).File);
            Assert.Equal(Eight, back.RefusalOf(7).FirstRefusedUtc);
            Assert.Equal(new[] { "files-changed:x" }, back.Marks());
        }
    }
}
