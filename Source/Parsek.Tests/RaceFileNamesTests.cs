using System;
using System.Collections.Generic;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>The exchange's hashes, file names and paths (multiplayer R3E-01; design 4.1, 6.3).</summary>
    public class RaceFileNamesTests
    {
        private const string Id = "0123456789abcdef0123456789abcdef";
        private const string Hash = "00ff00ff00ff00ff";

        [Fact]
        public void TheNameHash_IsTheSidecarsOwn()
        {
            var random = new Random(7);
            foreach (int length in new[] { 0, 1, 63, 64, 65, 5000 })
            {
                var bytes = new byte[length];
                random.NextBytes(bytes);
                Assert.Equal(SidecarContentHash.Compute(bytes), RaceHash.Name64(bytes));
                Assert.True(RaceHash.IsName64(RaceHash.Name64(bytes)));
                Assert.True(RaceHash.IsProof256(RaceHash.Proof256(bytes)));
            }
            // FIPS 180-2, the one-block sample.
            Assert.Equal("ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad",
                RaceHash.Proof256(new[] { (byte)'a', (byte)'b', (byte)'c' }));
            Assert.False(RaceHash.IsName64(null));
            Assert.False(RaceHash.IsName64(Hash.ToUpperInvariant()));
            Assert.False(RaceHash.IsName64(Hash + "0"));
            Assert.False(RaceHash.IsProof256(Hash));
        }

        [Fact]
        public void EveryNameWritten_ReadsBack()
        {
            foreach (int seq in new[] { 1, 42, 999999, 1000000, RaceFileNames.MaxSeq })
            {
                RaceFileName standing = Parsed(RaceFileNames.Standing(seq));
                Assert.Equal(RaceFileKind.Standing, standing.FileKind);
                Assert.Equal(seq, standing.Seq);
            }
            Assert.Equal("000042.pstd", RaceFileNames.Standing(42));
            foreach (var kind in new Dictionary<string, RaceFileKind>
            {
                { RaceFileNames.TrajectorySuffix, RaceFileKind.Trajectory },
                { RaceFileNames.GhostSuffix, RaceFileKind.Ghost },
                { RaceFileNames.TreeSuffix, RaceFileKind.Tree },
            })
            {
                RaceFileName payload = Parsed(RaceFileNames.Payload(Id, Hash, kind.Key));
                Assert.Equal(kind.Value, payload.FileKind);
                Assert.Equal(Id, payload.Id);
                Assert.Equal(Hash, payload.Hash);
            }
        }

        private static RaceFileName Parsed(string name)
        {
            RaceFileName file;
            string ignored;
            Assert.True(RaceFileNames.TryParse(name, out file, out ignored), name);
            Assert.Null(ignored);
            return file;
        }

        [Theory]
        [InlineData("000005 (1).pstd", "conflict-copy")]
        [InlineData("000005 (Vera's conflicted copy 2026-12-22).pstd", "conflict-copy")]
        [InlineData("000005.sync-conflict-20261222-101010-ABCDEFG.pstd", "conflict-copy")]
        [InlineData("000005.pstd.0a1b2c3d.tmp", "temp")]
        [InlineData("000005.pstd.bak.1", "temp")]
        [InlineData("000005.pstd.parsek-part", "temp")]
        [InlineData("~syncthing~000005.pstd.tmp", "temp")]
        [InlineData("5.pstd", "unknown")]
        [InlineData("0000005.pstd", "unknown")]
        [InlineData("000000.pstd", "unknown")]
        [InlineData("-00005.pstd", "unknown")]
        [InlineData("+00005.pstd", "unknown")]
        [InlineData("1000000000.pstd", "unknown")]
        [InlineData("99999999999999999999.pstd", "unknown")]
        [InlineData("000005.PSTD", "unknown")]
        [InlineData(".pstd", "unknown")]
        [InlineData("desktop.ini", "unknown")]
        [InlineData("", "unknown")]
        [InlineData(Id + ".prec", "unknown")]
        [InlineData(Id + ".00FF00FF00FF00FF.prec", "unknown")]
        [InlineData(Id + ".00ff00ff00ff00ff.prec.txt", "unknown")]
        [InlineData("nul.00ff00ff00ff00ff.prec", "unknown")]
        [InlineData("..00ff00ff00ff00ff.prec", "unknown")]
        public void NoOtherNameIsRead(string name, string why)
        {
            RaceFileName file;
            string ignored;
            Assert.False(RaceFileNames.TryParse(name, out file, out ignored));
            Assert.Equal(RaceFileKind.None, file.FileKind);
            Assert.Equal(why, ignored);
        }

        [Theory]
        [InlineData(Id, true)]
        [InlineData("01234567-89ab-cdef-0123-456789abcdef", true)]
        [InlineData("tree_1", true)]
        [InlineData("com10", true)]
        [InlineData(null, false)]
        [InlineData("", false)]
        [InlineData("a.b", false)]
        [InlineData("a ", false)]
        [InlineData("a/b", false)]
        [InlineData("..", false)]
        [InlineData("a:b", false)]
        [InlineData("caf\u00e9", false)]
        [InlineData("NUL", false)]
        [InlineData("com1", false)]
        [InlineData("LPT9", false)]
        [InlineData("01234567890123456789012345678901234567890", false)]
        public void AnIdFromASharedFile(string id, bool safe)
        {
            Assert.Equal(safe, RaceFileNames.IsSafeSharedId(id));
        }

        [Fact]
        public void TheLongestPaths_AreThoseOfTheLongestNames()
        {
            string file = RaceFileNames.Payload(new string('x', 40), Hash, "_ghost.craft") + ".12345678.tmp";
            Assert.Equal(("/players/" + RaceIds.NewPlayerId() + "/payload/" + file).Length, RacePaths.LongestSharedPath);
            Assert.Equal(("/Parsek/Race/rivals/p_0123456789/incoming/" + file).Length, RacePaths.LongestLocalPath);
            Assert.Equal(".12345678".Length + FileIOUtils.SafeWriteTempSuffix.Length, RacePaths.TemporarySuffixLength);
            Assert.Equal("own/standings/000007.pstd", RacePaths.OwnStanding(7));
            string tree = RaceFileNames.Payload(new string('x', 40), Hash, ".cfg") + RaceFileNames.PartSuffix;
            Assert.InRange(("/" + RacePaths.SharedTrees(RaceIds.NewPlayerId()) + "/" + tree).Length, 0, RacePaths.LongestSharedPath);
            Assert.InRange(("/Parsek/Race/" + RacePaths.RivalTrees(RacePaths.RivalFolder("p_0123456789")) + "/" + tree).Length, 0, RacePaths.LongestLocalPath);
        }

        [Fact]
        public void ShortIds_AreToldApartByLength()
        {
            string player = "p_0123456789abcdef0123456789abcdef";
            var taken = new List<string>();
            Assert.Equal("p_012345", RaceIds.ShortId(player, taken));
            taken.Add("p_012345");
            Assert.Equal("p_0123456789", RaceIds.ShortId(player, taken));
            for (int length = 12; length < player.Length; length += 4)
                taken.Add(player.Substring(0, length));
            Assert.Equal(player, RaceIds.ShortId(player, taken));
        }
    }
}
