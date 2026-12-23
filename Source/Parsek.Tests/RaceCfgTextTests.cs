using System;
using System.Linq;
using System.Text;
using Parsek.Tests.Generators;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// What reaches stock's cfg parser from a race file (multiplayer R1-08): a file that is half
    /// there, not text, oversized or crafted is refused with a reason and never throws.
    /// </summary>
    public class RaceCfgTextTests
    {
        private static string Refusal(byte[] bytes)
        {
            ConfigNode node;
            string reason;
            Assert.False(RaceCfgText.TryParse(bytes, out node, out reason));
            Assert.Null(node);
            Assert.False(string.IsNullOrEmpty(reason));
            return reason;
        }

        private static string Refusal(string text)
        {
            return Refusal(Encoding.UTF8.GetBytes(text));
        }

        private static ConfigNode Parsed(string text)
        {
            ConfigNode node;
            string reason;
            Assert.True(RaceCfgText.TryParse(Encoding.UTF8.GetBytes(text), out node, out reason), reason);
            Assert.Null(reason);
            return node;
        }

        [Fact]
        public void AWholeFile_ReadsAsStockReadsIt()
        {
            ConfigNode race = InMemoryRaceFolder.RaceCfg();
            race.GetNode("DIFFICULTY").AddNode("CAREER").AddValue("funds", "25000");
            string text = InMemoryRaceFolder.CfgText(race);
            Assert.Equal(ConfigNode.Parse(text).ToString(), Parsed(text).ToString());
            Assert.Equal(text, InMemoryRaceFolder.CfgText(Parsed(text)));
            Assert.Equal(text, InMemoryRaceFolder.CfgText(Parsed("\uFEFF" + text)));
            Assert.Equal(text, InMemoryRaceFolder.CfgText(Parsed("// a note\n\n" + text.Replace("\r\n", "\n"))));
        }

        [Theory]
        [InlineData("a = 1\n  A  \n\t{\n b=2=3\n\t c =\n = d\n}\nA\n{\n}\na = 4\n")]
        [InlineData("A\n\n// between\n{\n// a = 1\n  B\n{\n}\nb = x y  z / w\n}\n// last\n")]
        [InlineData("caf\u00e9 = \u65e5\u672c\n  \u00a0\nkey\twith tab = v\tw\n")]
        public void OddButWhole_ReadsAsStockReadsIt(string text)
        {
            Assert.Equal(ConfigNode.Parse(text).ToString(), Parsed(text).ToString());
        }

        [Fact]
        public void EveryCutOfARaceFile_IsRefused()
        {
            string text = InMemoryRaceFolder.CfgText(InMemoryRaceFolder.RaceCfg());
            byte[] whole = Encoding.UTF8.GetBytes(text);
            for (int cut = 0; cut < whole.Length; cut++)
            {
                ConfigNode node;
                string reason;
                RaceManifest manifest = null;
                bool read = RaceCfgText.TryParse(whole.Take(cut).ToArray(), out node, out reason)
                    && RaceManifestCodec.TryReadRace(node, out manifest, out reason);
                Assert.False(read, "cut at " + cut);
                Assert.Null(manifest);
                Assert.False(string.IsNullOrEmpty(reason), "cut at " + cut);
            }
        }

        [Fact]
        public void Empty()
        {
            Assert.Equal("empty", Refusal((byte[])null));
            Assert.Equal("empty", Refusal(new byte[0]));
            Assert.Equal("empty", Refusal("\uFEFF"));
        }

        [Fact]
        public void NotText()
        {
            Assert.Equal("not-text", Refusal(new byte[4096]));
            Assert.Equal("not-text", Refusal("name = a\0b\n"));
            Assert.Equal("not-text", Refusal(new byte[] { (byte)'a', 0xFF, 0xFE, (byte)'\n' }));
            Assert.Equal("not-text", Refusal("name = a\rb\n"));
        }

        [Theory]
        [InlineData("name = a")]
        [InlineData("NODE\n")]
        [InlineData("NODE\n{\n")]
        [InlineData("NODE\n{\nname = a\n")]
        public void HalfThere(string text)
        {
            Assert.Equal("truncated", Refusal(text));
        }

        [Theory]
        [InlineData("{\n}\n", 1)]
        [InlineData("a = 1\n}\n", 2)]
        [InlineData("NODE\na = 1\n", 2)]
        [InlineData("NODE\nNODE\n{\n}\n", 2)]
        [InlineData("NODE\n}\n", 2)]
        [InlineData("NODE {\n}\n", 1)]
        [InlineData("a = {\n", 1)]
        [InlineData("a = 1}\n", 1)]
        [InlineData("a = //nas/race\n", 1)]
        [InlineData("a = 1 // note\n", 1)]
        public void ALineStockWouldBend(string text, int line)
        {
            Assert.Equal("bad-line:" + line, Refusal(text));
        }

        [Fact]
        public void Deep()
        {
            Func<int, string> nested = depth =>
                string.Concat(Enumerable.Repeat("N\n{\n", depth)) + string.Concat(Enumerable.Repeat("}\n", depth));
            Assert.Equal(1, Parsed(nested(RaceCfgText.MaxDepth)).nodes.Count);
            Assert.Equal("too-deep", Refusal(nested(RaceCfgText.MaxDepth + 1)));
            // As deep as the byte limit allows: stock's recursion would end the process here.
            Assert.Equal("too-many-lines", Refusal(nested(RaceCfgText.MaxBytes / 8)));
        }

        [Fact]
        public void Long()
        {
            string line = "a = 1\n";
            Assert.Equal(RaceCfgText.MaxLines,
                Parsed(string.Concat(Enumerable.Repeat(line, RaceCfgText.MaxLines))).values.Count);
            Assert.Equal("too-many-lines", Refusal(string.Concat(Enumerable.Repeat(line, RaceCfgText.MaxLines + 1))));
        }

        [Fact]
        public void NoSingleDamagedByte_Throws()
        {
            byte[] whole = Encoding.UTF8.GetBytes(InMemoryRaceFolder.CfgText(InMemoryRaceFolder.PlayerCfg()));
            foreach (byte damage in new byte[] { 0, (byte)'{', (byte)'}', (byte)'\n', (byte)'=', (byte)'/', 0x80, 0xFF })
            {
                for (int i = 0; i < whole.Length; i++)
                {
                    byte[] bytes = (byte[])whole.Clone();
                    bytes[i] = damage;
                    ConfigNode node;
                    PlayerManifest player;
                    string reason;
                    if (!RaceCfgText.TryParse(bytes, out node, out reason)
                        || !RaceManifestCodec.TryReadPlayer(node, out player, out reason))
                        Assert.False(string.IsNullOrEmpty(reason));
                }
            }
        }
    }
}
