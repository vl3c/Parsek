using System;
using System.Collections.Generic;
using System.Linq;
using Parsek.Tests.Generators;
using Parsek.Tests.Race.Sim;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Two players share with each other and take each other's standings in for twenty ticks, over one synced folder
    /// in memory, while somebody changes their files (multiplayer R3E-19; design 7.15). The boards of such a
    /// race are T-31's; <see cref="RaceSyncSimulatorTests"/> does the same with drawn events.
    /// </summary>
    [Collection("Sequential")]
    public class RaceSyncLoopbackTests : IDisposable
    {
        private const int Ticks = 20;
        private static readonly DateTime Eight = new DateTime(2026, 12, 23, 20, 0, 0, DateTimeKind.Utc);

        private readonly List<string> logLines = new List<string>();
        private readonly FakeSyncedStore store = new FakeSyncedStore(SimSchedule.FromSeed(20));
        private readonly RaceSimMachine ana, ben;

        public RaceSyncLoopbackTests()
        {
            ParsekLog.ResetTestOverrides();
            RaceGate.Clear(out _);
            RaceFreeze.ResetForTesting();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            store.AddMachine("Ana");
            store.AddMachine("Ben");
            ana = Joins("Ana", '1');
            ben = Joins("Ben", '2');
            store.Write("Ana", RaceManifestCodec.RaceFileName, RaceFolderBuilder.Cfg(InMemoryRaceFolder.RaceCfg()));
            store.RunUntilQuiet();
        }

        public void Dispose()
        {
            RaceFreeze.ResetForTesting();
            RaceGate.Clear(out _);
            ParsekLog.ResetTestOverrides();
        }

        private RaceSimMachine Joins(string name, char digit)
        {
            var machine = new RaceSimMachine(store, name, InMemoryRaceFolder.PlayerId(digit), Eight);
            store.Write(name, RacePaths.SharedPlayer(machine.PlayerId) + "/" + RaceManifestCodec.PlayerFileName,
                RaceFolderBuilder.Cfg(InMemoryRaceFolder.PlayerCfg(machine.PlayerId, name)));
            store.RunUntilQuiet();
            return machine;
        }

        private void Tick(RaceSimMachine m)
        {
            m.EnterScene();
            for (int frame = 0; m.Frame(); frame++)
                Assert.True(frame < 1000, "it does not end");
            m.LeaveScene();
            store.RunUntilQuiet();
            m.Clock.AdvanceReal(TimeSpan.FromMinutes(1));
        }

        /// <summary>What a player really shared under each number, whatever became of it in the shared folder.</summary>
        private static byte[] Real(RaceSimMachine m, int seq)
        {
            return m.Files.Files[RacePaths.OwnStanding(seq)];
        }

        private static int Highest(RaceSimMachine m)
        {
            return OwnMirror.Scan(m.Files, m.PlayerId).HighestSeq;
        }

        /// <summary>The standing a player goes by is one that the other really wrote, and he never goes back.</summary>
        private static int AssertGoesByARealOne(RaceSimMachine m, RaceSimMachine of, int before)
        {
            RivalStandingVerdict verdict = m.VerdictOf(of.PlayerId).Value;
            Assert.True(verdict.AppliedSeq >= before, m.Name + " went back to " + verdict.AppliedSeq + " from " + before);
            Assert.Empty(verdict.Disagreements);
            if (verdict.Shared == null)
                return 0;
            Standing real;
            Assert.True(StandingCodec.TryRead(Real(of, verdict.AppliedSeq), out real, out _));
            Assert.Equal(StandingCodec.Digest(real), StandingCodec.Digest(verdict.Shared));
            return verdict.AppliedSeq;
        }

        [Fact]
        public void TwentyTicksWithoutAnEdit_LeaveNoMark_AndEveryReceiptIsTrue()
        {
            int ofAna = 0, ofBen = 0;
            for (int tick = 1; tick <= Ticks; tick++)
            {
                RaceSimMachine flies = tick % 3 == 0 ? ben : ana;
                flies.Flights.Add(new FakePublicState.Flight { Id = flies.Name + tick, Tree = "t" + tick % 4 });
                if (tick % 5 == 0)
                    ben.NewGame();
                Tick(ana);
                Tick(ben);
                ofBen = AssertGoesByARealOne(ana, ben, ofBen);
                ofAna = AssertGoesByARealOne(ben, ana, ofAna);
                Assert.Equal(Highest(ana), ofAna);
                Assert.Empty(ben.VerdictOf(ana.PlayerId).Value.Marks);
                Assert.Empty(ana.VerdictOf(ben.PlayerId).Value.Marks);
            }
            Tick(ana);
            Assert.Equal(Highest(ben), AssertGoesByARealOne(ana, ben, ofBen));

            foreach (RaceSimMachine m in new[] { ana, ben })
            {
                RaceSimMachine other = m == ana ? ben : ana;
                int last = 0;
                for (int seq = 1; seq <= Highest(m); seq++)
                {
                    Standing s;
                    Assert.True(StandingCodec.TryRead(Real(m, seq), out s, out _));
                    foreach (KeyValuePair<string, int> seen in s.Seen)
                    {
                        Assert.Equal(other.PlayerId, seen.Key);
                        Assert.InRange(seen.Value, last, Highest(other));
                        Assert.Equal(RaceHash.Proof256(Real(other, seen.Value)), s.SeenProofs[seen.Key]);
                        last = seen.Value;
                    }
                }
                Assert.InRange(last, 3, Highest(other));
            }
            // Each once: what was applied is not applied again at the next poll.
            Assert.All(logLines.Where(l => l.Contains("rival's standing applied: ")).GroupBy(l => l), g => Assert.Single(g));
            Assert.DoesNotContain(logLines, l => l.Contains("[WARN][RaceSync] rival") || l.Contains("[ERROR]"));
        }

        /// <summary>
        /// Every fourth tick a file of Ana's is changed or taken away while she does not play, and it is put back four
        /// polls later. Ben, who has seen the real one, marks it and goes on with what he has.
        /// </summary>
        [Fact]
        public void TwentyTicksWithEdits_NeverPutAChangedFileIntoEffect()
        {
            int ofAna = 0, marked = 0;
            var words = new HashSet<string>();
            string path = null;
            byte[] was = null;
            for (int tick = 1; tick <= Ticks; tick++)
            {
                if (path != null && tick % 4 == 0)
                {
                    store.ForeignEdit(path, was);
                    path = null;
                }
                store.RunUntilQuiet();
                if (path == null)
                {
                    ana.Flights.Add(new FakePublicState.Flight { Id = "a" + tick, Tree = "t" + tick });
                    Tick(ana);
                }
                Tick(ben);
                ofAna = AssertGoesByARealOne(ben, ana, ofAna);
                if (path == null)
                {
                    Assert.Empty(ben.VerdictOf(ana.PlayerId).Value.Marks);
                    Assert.Equal(Highest(ana), ofAna);
                    // The next game looks at what it has once more.
                    // Another version of the one before the newest, the newest gone, another version of it, and half of it.
                    int kind = tick / 4 % 4;
                    path = RacePaths.SharedStandings(ana.PlayerId) + "/" + RaceFileNames.Standing(kind == 1 ? Highest(ana) - 1 : Highest(ana));
                    Assert.True(store.TryReadCloud(path, out was));
                    if (kind == 2)
                        store.ForeignDelete(path);
                    else
                        store.ForeignEdit(path, Edited(was, kind != 0));
                    ben.NewGame();
                }
                else
                {
                    marked += ben.VerdictOf(ana.PlayerId).Value.Marks.Count;
                    words.UnionWith(ben.VerdictOf(ana.PlayerId).Value.Marks);
                    Assert.Equal(ofAna, RivalCache.ReadVerdicts(ben.Files).Single().AppliedSeq);
                }
            }
            Assert.True(marked >= 4, "marked " + marked);
            Assert.True(words.IsSupersetOf(new[] { "files-changed:two-versions", "files-changed:changed", "files-changed:backwards" }), string.Join(" ", words));
            Assert.DoesNotContain(logLines, l => l.Contains("[ERROR]"));
        }

        /// <summary>
        /// The same edits while she plays: her game puts the file back in its second look a minute later, and what
        /// Ben holds against her goes.
        /// </summary>
        [Fact]
        public void ATakenOrChangedFile_IsPutBackByItsPlayersGame_AndTheMarkGoes()
        {
            for (int kind = 0; kind < 4; kind++)
            {
                ana.Flights.Add(new FakePublicState.Flight { Id = "a" + kind, Tree = "t" + kind });
                Tick(ana);
                Tick(ben);
                string path = RacePaths.SharedStandings(ana.PlayerId) + "/" + RaceFileNames.Standing(Highest(ana));
                byte[] was, now;
                Assert.True(store.TryReadCloud(path, out was));
                if (kind == 2)
                    path = store.List("Ana", RacePaths.SharedPayload(ana.PlayerId)).Select(f => f.Path).First(p => p.Contains("/a2."));
                Assert.True(store.TryReadCloud(path, out was));
                if (kind == 1)
                    store.ForeignDelete(path);
                else
                    store.ForeignEdit(path, kind == 2 ? new byte[] { 1 } : Edited(was, kind == 3));
                store.RunUntilQuiet();
                ben.NewGame();
                logLines.Clear();
                // Ben alone, for as long as he needs to call it changed.
                for (int poll = 0; poll < 3; poll++)
                    Tick(ben);
                Assert.Equal(kind == 2 ? 0 : 1, ben.VerdictOf(ana.PlayerId).Value.Marks.Count);
                Tick(ana);
                Assert.False(store.TryReadCloud(path, out now) && now.SequenceEqual(was));
                Tick(ana);
                Assert.True(store.TryReadCloud(path, out now) && now.SequenceEqual(was), path);
                Assert.Contains(logLines, l => l.Contains("put back into the shared folder: files=1 first=" + path.Substring(path.LastIndexOf('/') + 1)));
                Tick(ben);
                Assert.Empty(ben.VerdictOf(ana.PlayerId).Value.Marks);
                Assert.Equal(Highest(ana), ben.VerdictOf(ana.PlayerId).Value.AppliedSeq);
            }
        }

        private static byte[] Edited(byte[] standing, bool proves)
        {
            Standing s;
            Assert.True(StandingCodec.TryRead(standing, out s, out _));
            if (!proves)
                return standing.Take(standing.Length / 2).ToArray();
            s.ShareNote = "somebody was here";
            return StandingCodec.Write(s, s.RaceFormat);
        }
    }
}
