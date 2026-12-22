using System;
using System.Collections.Generic;
using System.Linq;
using Parsek.Tests.Generators;
using Xunit;
using static Parsek.Tests.Generators.StandingBuilder;

namespace Parsek.Tests
{
    /// <summary>
    /// The scan of the player's own standings (multiplayer R3E-01; design 6.1, 7.15): files missing,
    /// extra, half-written, damaged and somebody else's, and what the session says of it once.
    /// </summary>
    [Collection("Sequential")]
    public class OwnMirrorTests : IDisposable
    {
        private const string Me = InMemoryRaceFolder.LocalPlayerId;
        private readonly List<string> logLines = new List<string>();
        private readonly InMemoryRaceFolder folder = new InMemoryRaceFolder();

        public OwnMirrorTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.VerboseOverrideForTesting = true;
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
        }

        private static string PathOf(int seq)
        {
            return RacePaths.OwnStanding(seq);
        }

        /// <summary>Standings 1 to <paramref name="count"/>, each proving the one before.</summary>
        private void Chain(int count)
        {
            byte[] before = null;
            for (int seq = 1; seq <= count; seq++)
                before = folder.Files[PathOf(seq)] = Bytes(Node(seq, before));
        }

        /// <summary>The scan, which must leave the folder as it was.</summary>
        private OwnMirrorState Scan()
        {
            string[] before = folder.Files.Select(f => f.Key + RaceHash.Name64(f.Value)).ToArray();
            OwnMirrorState state = OwnMirror.Scan(folder, Me);
            Assert.Equal(before, folder.Files.Select(f => f.Key + RaceHash.Name64(f.Value)).ToArray());
            Assert.Empty(folder.Writes);
            return state;
        }

        [Fact]
        public void NoFolderYet()
        {
            OwnMirrorState state = Scan();
            Assert.Null(state.ListReason);
            Assert.Null(state.Latest);
            Assert.Equal(0, state.HighestSeq);
            folder.FailWith = "io:IOException";
            Assert.Equal("io:IOException", Scan().ListReason);
        }

        [Fact]
        public void AWholeChain()
        {
            Chain(3);
            OwnMirrorState state = Scan();
            Assert.Equal(new[] { 1, 2, 3 }, state.Standings.Keys);
            Assert.Equal(RaceHash.Proof256(folder.Files[PathOf(2)]), state.Standings[2]);
            Assert.Equal(3, state.Latest.Seq);
            Assert.Equal(3, state.HighestSeq);
            Assert.Equal(0, state.ChainBrokenAt);
            Assert.Equal(0, state.Gaps);
            Assert.Empty(state.Ignored);
            Assert.Empty(state.Refused);
        }

        [Fact]
        public void ALowerStamp_IsAGoodChain()
        {
            folder.Files[PathOf(1)] = Bytes(Node(1, null, "2026-12-22T10:00:00Z"));
            folder.Files[PathOf(2)] = Bytes(Node(2, folder.Files[PathOf(1)], "2026-12-20T10:00:00Z"));
            OwnMirrorState state = Scan();
            Assert.Equal(0, state.ChainBrokenAt);
            Assert.Equal(2, state.Latest.Seq);
        }

        [Fact]
        public void MissingOnes_AreGaps()
        {
            Chain(5);
            folder.Files.Remove(PathOf(1));
            folder.Files.Remove(PathOf(4));
            OwnMirrorState state = Scan();
            Assert.Equal(new[] { 2, 3, 5 }, state.Standings.Keys);
            Assert.Equal(2, state.Gaps);
            Assert.Equal(0, state.ChainBrokenAt);
        }

        [Fact]
        public void AnExchangedFile_BreaksTheChainAfterIt()
        {
            Chain(4);
            folder.Files[PathOf(2)] = Bytes(Node(2, folder.Files[PathOf(1)], "2026-12-22T11:00:00Z"));
            OwnMirrorState state = Scan();
            Assert.Equal(3, state.ChainBrokenAt);
            Assert.Equal(new[] { 1, 2, 3, 4 }, state.Standings.Keys);

            Chain(2);
            folder.Files[PathOf(2)] = Bytes(Node(2));
            Assert.Equal(2, Scan().ChainBrokenAt);
        }

        [Fact]
        public void ADamagedFile_IsRefused_AndItsNumberIsStillGivenOut()
        {
            Chain(3);
            folder.Files[PathOf(3)] = folder.Files[PathOf(3)].Take(100).ToArray();
            OwnMirrorState state = Scan();
            Assert.Equal(2, state.Latest.Seq);
            Assert.Equal(3, state.HighestSeq);
            Assert.StartsWith("000003.pstd:", Assert.Single(state.Refused));
            Assert.Equal(0, state.ChainBrokenAt);

            // The standing after a damaged one says what it should have been.
            Chain(3);
            folder.Files[PathOf(2)] = new byte[0];
            Assert.Equal(3, Scan().ChainBrokenAt);
        }

        [Fact]
        public void ForeignAndExtraFiles()
        {
            Chain(2);
            byte[] latest = folder.Files[PathOf(2)];
            folder.Files["own/standings/000002 (1).pstd"] = latest;
            folder.Files["own/standings/000003.pstd.0a1b2c3d.tmp"] = latest.Take(9).ToArray();
            folder.Files["own/standings/" + RaceFileNames.Payload(TreeId, Name, ".cfg")] = latest;
            folder.Files["own/standings/notes.txt"] = new byte[] { 1 };
            folder.Files["own/standings/sub/000009.pstd"] = latest;
            folder.Files[PathOf(3)] = latest;
            folder.Files[PathOf(4)] = Bytes(Node(4, latest, playerId: InMemoryRaceFolder.PlayerId('1')));
            folder.Files[PathOf(5)] = Bytes(InMemoryRaceFolder.RaceCfg());
            folder.Files[PathOf(6)] = new byte[StandingCodec.MaxBytes + 1];
            OwnMirrorState state = Scan();
            Assert.Equal(new[] { 1, 2 }, state.Standings.Keys);
            Assert.Equal(2, state.Latest.Seq);
            Assert.Equal(6, state.HighestSeq);
            Assert.Equal(new[] { "000002 (1).pstd:conflict-copy", "000003.pstd.0a1b2c3d.tmp:temp", TreeId + "." + Name + ".cfg:unknown",
                "notes.txt:unknown", "sub:unknown" }, state.Ignored);
            Assert.Equal(new[] { "000003.pstd:other-seq", "000004.pstd:other-player", "000005.pstd:missing:STANDING",
                "000006.pstd:too-large" }, state.Refused);
        }

        // ------------------------------------------------------------------ what the session says

        private string[] Said(RaceSyncDriver driver)
        {
            logLines.Clear();
            driver.OnSessionStart(source, new StandingLook { DisplayName = "Vera" });
            return logLines.Where(l => l.Contains("[RaceSync]")).ToArray();
        }

        private sealed class Source : IPublicStateSource
        {
            internal Func<PublicStateResult> Answer = () => new PublicStateResult { NotReadyReason = "re-fly" };

            public PublicStateResult Snapshot()
            {
                return Answer();
            }
        }

        private readonly Source source = new Source();

        private string[] SaidOfTheState(Func<PublicStateResult> answer)
        {
            source.Answer = answer;
            Said(new RaceSyncDriver(folder, Me));
            return logLines.Where(l => l.Contains("[RaceExport]")).ToArray();
        }

        [Fact]
        public void TheSession_SaysWhatItWouldShare()
        {
            Assert.Contains("[INFO][RaceExport] public state: notReady reason=re-fly", Assert.Single(SaidOfTheState(source.Answer)));

            var state = new PublicState(
                new List<PublicRecording> { new PublicRecording("a", "t", 1, 2.5, "Ship", false, Name, null, Name, false, null, 2, 4) },
                new List<PublicTree> { new PublicTree("t", "Trip", new byte[] { 1 }) },
                new List<PublicTreeNotReady> { new PublicTreeNotReady { TreeId = "u", Reason = "inert" } });
            string[] lines = SaidOfTheState(() => new PublicStateResult { Shared = state });
            Assert.Equal(2, lines.Length);
            Assert.Contains("public state: recordings=1 trees=1 frontierUT=2.5 digest="
                + PublicStateDigest.Compute(state, new StandingLook { DisplayName = "Vera" }) + " heldTrees=1", lines[0]);
            Assert.Contains("public state held trees: u:inert", lines[1]);

            Assert.Contains("[ERROR][RaceExport] public state: failed: System.InvalidOperationException",
                Assert.Single(SaidOfTheState(() => { throw new InvalidOperationException("x"); })));
        }

        [Fact]
        public void TheSession_SaysItOnce()
        {
            Chain(3);
            folder.Files.Remove(PathOf(1));
            for (int i = 0; i < 6; i++)
                folder.Files["own/standings/x" + i] = new byte[0];
            var driver = new RaceSyncDriver(folder, Me);
            string[] lines = Said(driver);
            Assert.Equal(2, lines.Length);
            Assert.Contains("own mirror: standings=2 latest=3 chain=ok gaps=1 ignored=6 refused=0", lines[0]);
            Assert.Contains("own mirror ignored: x0:unknown, x1:unknown, x2:unknown, x3:unknown, x4:unknown, ...", lines[1]);
            Assert.Empty(Said(driver));

            folder.Files.Remove(PathOf(2));
            folder.Files[PathOf(4)] = Bytes(Node(4));
            Assert.Contains("chain=broken at=4", Said(new RaceSyncDriver(folder, Me))[0]);
            folder.FailWith = "io:IOException";
            Assert.Contains("[WARN][RaceSync] own mirror: not read, reason=io:IOException",
                Assert.Single(Said(new RaceSyncDriver(folder, Me))));
        }
    }
}
