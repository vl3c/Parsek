using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>The compressor of shared files (multiplayer R3E-03): any inflater reads it, and its bytes are pinned.</summary>
    public class PortableDeflateTests
    {
        private static byte[] Compress(byte[] input)
        {
            var deflate = new PortableDeflate(input);
            while (!deflate.Step(int.MaxValue)) { }
            return deflate.ToArray();
        }

        internal static byte[] Inflate(byte[] compressed)
        {
            using (var from = new DeflateStream(new MemoryStream(compressed), CompressionMode.Decompress))
            using (var to = new MemoryStream())
            {
                from.CopyTo(to);
                return to.ToArray();
            }
        }

        private static byte[] SnapshotLike(int parts)
        {
            var text = new StringBuilder("VESSEL\n{\n");
            for (int i = 0; i < parts; i++)
                text.Append("\tPART\n\t{\n\t\tname = fuelTank\n\t\tpersistentId = ").Append(100000 + i * 1111)
                    .Append("\n\t\tpos = 0,").Append(i * 37 % 101).Append(".5,").Append(i).Append("\n\t}\n");
            return Encoding.UTF8.GetBytes(text.Append("}\n").ToString());
        }

        public static IEnumerable<object[]> Inputs()
        {
            var random = new Random(7);
            var noise = new byte[40000];
            random.NextBytes(noise);
            // Counts that grow like Fibonacci's numbers ask for codes longer than the format has.
            var skewed = new List<byte>();
            for (int value = 0, count = 1, next = 1; value < 20; value++)
            {
                skewed.AddRange(Enumerable.Repeat((byte)value, count));
                int sum = count + next;
                count = next;
                next = sum;
            }
            yield return new object[] { "empty", new byte[0] };
            yield return new object[] { "one", new byte[] { 65 } };
            yield return new object[] { "two", new byte[] { 65, 65 } };
            yield return new object[] { "zeros", new byte[300000] };
            yield return new object[] { "noise", noise };
            yield return new object[] { "noise twice, a window apart", noise.Concat(noise).ToArray() };
            yield return new object[] { "skewed", skewed.OrderBy(_ => random.Next()).ToArray() };
            yield return new object[] { "snapshot", SnapshotLike(400) };
        }

        [Theory]
        [MemberData(nameof(Inputs))]
        public void AnyInflaterReadsIt_AndTheStepsDoNotShow(string name, byte[] input)
        {
            byte[] whole = Compress(input);
            Assert.True(input.SequenceEqual(Inflate(whole)), name);
            var stepped = new PortableDeflate(input);
            int steps = 1;
            while (!stepped.Step(1000))
                steps++;
            Assert.True(whole.SequenceEqual(stepped.ToArray()), name);
            Assert.True(steps >= input.Length / 1300, name + " took " + steps + " steps");
        }

        /// <summary>
        /// Never re-pin this for a race that exists: a file's name is the hash of its bytes, so other
        /// bytes for the same flight are a second file for every rival.
        /// </summary>
        [Fact]
        public void TheBytes_AreThese_OnEveryMachine()
        {
            byte[] compressed = Compress(SnapshotLike(400));
            Assert.Equal("3617 93c0ebc1cde18360", compressed.Length + " " + RaceHash.Name64(compressed));
            Assert.Throws<InvalidOperationException>(() => new PortableDeflate(new byte[1]).ToArray());
        }
    }
}
