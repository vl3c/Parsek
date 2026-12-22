using System;
using System.IO;
using System.Linq;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// FixtureCorpus.LoadNode against stock's ConfigNode.Load: every sweep over the committed
    /// fixtures reads them through the faster reader, so it must give the same tree.
    /// </summary>
    [Collection("Sequential")]
    public class FixtureCorpusReaderTests
    {
        private static string Text(ConfigNode node)
        {
            var text = new System.Text.StringBuilder();
            Append(text, node);
            return text.ToString();
        }

        // Every field stock's reader fills, unambiguously: lengths first, null told from empty.
        private static void Append(System.Text.StringBuilder to, ConfigNode node)
        {
            void Field(string s) => to.Append(s == null ? "-" : s.Length + ":" + s).Append('|');
            Field(node.name); Field(node.id); Field(node.comment);
            to.Append('v').Append(node.values.Count).Append('|');
            foreach (ConfigNode.Value v in node.values) { Field(v.name); Field(v.value); Field(v.comment); }
            to.Append('n').Append(node.nodes.Count).Append('|');
            foreach (ConfigNode child in node.nodes) Append(to, child);
        }

        // One in this many of the distinct sidecar texts and saves; the whole set (every text, every
        // save) was compared once when the reader was written, 2026-12-22, and is run again by
        // setting this to 1.
        private const int Stride = 12;

        [Fact]
        public void SidecarTexts_ReadAsStockReadsThem()
        {
            string[] files = FixtureCorpus.DistinctByContent(
                Directory.GetFiles(FixtureCorpus.HarnessSavesRoot(), "*.prec.txt", SearchOption.AllDirectories)
                    .OrderBy(p => p.Replace('\\', '/'), StringComparer.Ordinal)).ToArray();
            Assert.True(files.Length >= 100, "only " + files.Length + " sidecar texts found");
            int plain = 0, compared = 0;
            for (int i = 0; i < files.Length; i += Stride)
            {
                compared++;
                if (FixtureCorpus.TryReadPlain(File.ReadAllText(files[i]), null, null, out ConfigNode read)) plain++;
                Assert.True(Text(ConfigNode.Load(files[i])) == Text(read ?? FixtureCorpus.LoadNode(files[i])), files[i]);
            }
            Assert.True(plain == compared, "only " + plain + " of " + compared + " texts took the fast path");
        }

        [Fact]
        public void SaveScenarios_ReadAsStockReadsThem()
        {
            var dirs = FixtureCorpus.SaveDirs();
            int plain = 0, compared = 0;
            for (int i = 0; i < dirs.Count; i += Stride)
            {
                string sfs = Path.Combine(dirs[i], "persistent.sfs");
                compared++;
                if (FixtureCorpus.TryReadPlain(File.ReadAllText(sfs), "GAME", "SCENARIO", out _)) plain++;
                ConfigNode stock = ConfigNode.Load(sfs), read = FixtureCorpus.LoadNode(sfs, "GAME", "SCENARIO");
                Assert.Equal(stock.nodes.Count, read.nodes.Count);
                ConfigNode a = stock.GetNode("GAME") ?? stock, b = read.GetNode("GAME") ?? read;
                Assert.Equal(a.values.Count, b.values.Count);
                Assert.Equal(a.GetNodes("SCENARIO").Select(Text), b.GetNodes("SCENARIO").Select(Text));
            }
            Assert.True(plain * 2 > compared, "only " + plain + " of " + compared + " saves took the fast path");
        }

        [Theory]
        [InlineData(true, "A\n{\n\tx = 1\n\ty = \n\t= z\n\tk = a = b\n\tB\n\t{\n\t}\n}\nlast = 2")]
        [InlineData(true, "// top\nA // note\n{\n  u = http://x.y/z\n  t = a\tb\n  // only\n}")]
        [InlineData(true, "PART(extra)\n{\nname = q\n}")]
        [InlineData(true, "A\r\n{\r\n\tx = 1 / 2 = 3 //= 4\r\n\ty = 5 /\r\n\t/ = 6\r\n}\r")]
        [InlineData(true, "x / y // = 1\n{\n}")]
        [InlineData(false, "A { x = 1 }")]
        [InlineData(false, "A\n{\nx = {0} of {1}\n}")]
        [InlineData(false, "A\n{\nx = 1")]
        [InlineData(false, "x = 1\nA\ny = 2")]
        [InlineData(false, "{\nx = 1\n}")]
        [InlineData(false, "}\nx = 1")]
        [InlineData(false, "x = caf\u00e9 / bar")]
        [InlineData(false, "x = a\u00ad//b")]
        public void EdgeForms_ReadAsStockReadsThem_OrGoToStock(bool fast, string text)
        {
            string path = Path.Combine(Path.GetTempPath(), "parsek-corpus-reader-" + Guid.NewGuid().ToString("N"));
            File.WriteAllText(path, text);
            try
            {
                Assert.Equal(fast, FixtureCorpus.TryReadPlain(File.ReadAllText(path), null, null, out _));
                Assert.Equal(Text(ConfigNode.Load(path)), Text(FixtureCorpus.LoadNode(path)));
            }
            finally { File.Delete(path); }
        }

        // catches: the skipped children of a save's GAME node taking a kept one with them.
        [Fact]
        public void ChildOnly_LeavesOutTheOtherChildrenOfTheParentAlone()
        {
            string text = "GAME\n{\nv = 1\nFLIGHTSTATE\n{\nVESSEL\n{\nSCENARIO\n{\nn = no\n}\n}\n}\nSCENARIO\n{\nn = yes\nROW\n{\n}\n}\n}\nOTHER\n{\nROW\n{\n}\n}";
            Assert.True(FixtureCorpus.TryReadPlain(text, "GAME", "SCENARIO", out ConfigNode root));
            ConfigNode game = root.GetNode("GAME");
            Assert.Equal("1", game.GetValue("v"));
            ConfigNode only = Assert.Single(game.GetNodes());
            Assert.Equal("yes", only.GetValue("n"));
            Assert.Single(only.GetNodes("ROW"));
            Assert.Single(root.GetNode("OTHER").GetNodes("ROW"));
        }

        // catches: a content key that misses a changed, moved or dropped byte, which would hand one
        // fixture's file to another.
        [Fact]
        public void Hash_TellsEveryOneByteChangeApart()
        {
            var seen = new System.Collections.Generic.HashSet<string>(StringComparer.Ordinal);
            var bytes = new byte[41];
            Assert.True(seen.Add(FixtureCorpus.Hash(bytes)));
            Assert.True(seen.Add(FixtureCorpus.Hash(new byte[40])));
            for (int at = 0; at < bytes.Length; at++)
                foreach (byte value in new byte[] { 1, 2, 128, 255 })
                {
                    bytes[at] = value;
                    Assert.True(seen.Add(FixtureCorpus.Hash(bytes)), at + "=" + value);
                    bytes[at] = 0;
                }
        }
    }
}
