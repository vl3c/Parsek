using System;

namespace Parsek
{
    /// <summary>
    /// A Deflate (RFC 1951) writer whose output depends on its input alone. The platform's
    /// DeflateStream asks whatever zlib it was built with, so one text gives different bytes on two
    /// PCs, and a file whose NAME is the hash of its bytes must be the same file everywhere. Any
    /// inflater reads the result. Nothing here may change once a race shared a file: the same flight
    /// would get a second name.
    ///
    /// <para>The work is cut into steps: <see cref="Step"/> takes the next bytes of the input, so a
    /// caller on the game's own thread decides how much one frame pays.</para>
    /// </summary>
    internal sealed class PortableDeflate
    {
        private const int WindowSize = 32768;
        private const int WindowMask = WindowSize - 1;
        private const int HashBits = 15;
        private const int MinMatch = 3;
        private const int MaxMatch = 258;
        /// <summary>Earlier places with the same three bytes looked at for a longer match.</summary>
        private const int MaxChain = 64;
        /// <summary>A match this long is taken without a look at the next byte.</summary>
        private const int GoodMatch = 32;
        private const int BlockSymbols = 16384;

        private const int EndOfBlock = 256;
        private const int LiteralCodes = 286;
        private const int DistanceCodes = 30;
        private const int LengthCodes = 19;
        private const int MaxCodeBits = 15;
        private const int MaxLengthCodeBits = 7;

        private static readonly int[] LengthBase =
        {
            3, 4, 5, 6, 7, 8, 9, 10, 11, 13, 15, 17, 19, 23, 27, 31, 35, 43, 51, 59, 67, 83, 99, 115, 131, 163, 195, 227, 258
        };
        private static readonly int[] LengthExtra =
        {
            0, 0, 0, 0, 0, 0, 0, 0, 1, 1, 1, 1, 2, 2, 2, 2, 3, 3, 3, 3, 4, 4, 4, 4, 5, 5, 5, 5, 0
        };
        private static readonly int[] DistanceBase =
        {
            1, 2, 3, 4, 5, 7, 9, 13, 17, 25, 33, 49, 65, 97, 129, 193, 257, 385, 513, 769, 1025, 1537, 2049, 3073, 4097,
            6145, 8193, 12289, 16385, 24577
        };
        private static readonly int[] DistanceExtra =
        {
            0, 0, 0, 0, 1, 1, 2, 2, 3, 3, 4, 4, 5, 5, 6, 6, 7, 7, 8, 8, 9, 9, 10, 10, 11, 11, 12, 12, 13, 13
        };
        /// <summary>The order in which a block names the lengths of its length codes.</summary>
        private static readonly int[] LengthCodeOrder =
        {
            16, 17, 18, 0, 8, 7, 9, 6, 10, 5, 11, 4, 12, 3, 13, 2, 14, 1, 15
        };

        private readonly byte[] input;
        private readonly int[] head = new int[1 << HashBits];
        private readonly int[] previous = new int[WindowSize];
        /// <summary>A literal, or 256 + the length of a match whose distance is beside it.</summary>
        private readonly ushort[] symbols = new ushort[BlockSymbols];
        private readonly ushort[] distances = new ushort[BlockSymbols];
        private int symbolCount;
        private int position;
        private int indexed;
        private bool finished;

        private byte[] output = new byte[4096];
        private int outputLength;
        private uint bitBuffer;
        private int bitCount;

        internal PortableDeflate(byte[] input)
        {
            this.input = input ?? throw new ArgumentNullException(nameof(input));
            for (int i = 0; i < head.Length; i++)
                head[i] = -1;
        }

        /// <summary>The whole of <paramref name="input"/> at once.</summary>
        internal static byte[] Compress(byte[] input)
        {
            var deflate = new PortableDeflate(input);
            while (!deflate.Step(int.MaxValue)) { }
            return deflate.ToArray();
        }

        /// <summary>
        /// Takes about <paramref name="maxInputBytes"/> more of the input; true once all is written.
        /// The size of the steps changes nothing in the output.
        /// </summary>
        internal bool Step(int maxInputBytes)
        {
            if (finished)
                return true;
            long until = Math.Min(input.Length, (long)position + maxInputBytes);
            while (position < until)
            {
                if (symbolCount == BlockSymbols)
                    WriteBlock(false);
                NextSymbol();
            }
            if (position < input.Length)
                return false;
            WriteBlock(true);
            while (bitCount > 0)
                FlushByte();
            finished = true;
            return true;
        }

        /// <summary>The compressed bytes, once <see cref="Step"/> said that it is done.</summary>
        internal byte[] ToArray()
        {
            if (!finished)
                throw new InvalidOperationException("not finished");
            var result = new byte[outputLength];
            Buffer.BlockCopy(output, 0, result, 0, outputLength);
            return result;
        }

        // ------------------------------------------------------------------ matches

        private void NextSymbol()
        {
            int distance;
            int length = FindMatch(position, out distance);
            if (length >= MinMatch && length < GoodMatch && FindMatch(position + 1, out _) > length)
                length = 0;
            if (length < MinMatch)
            {
                symbols[symbolCount] = input[position];
                distances[symbolCount++] = 0;
                position++;
                return;
            }
            symbols[symbolCount] = (ushort)(EndOfBlock + length);
            distances[symbolCount++] = (ushort)distance;
            position += length;
        }

        private int FindMatch(int at, out int distance)
        {
            distance = 0;
            IndexUpTo(at);
            int longest = Math.Min(MaxMatch, input.Length - at);
            if (longest < MinMatch)
                return 0;
            int best = MinMatch - 1;
            int candidate = head[Hash(at)];
            for (int chain = 0; chain < MaxChain && candidate >= 0 && at - candidate <= WindowSize - 1; chain++)
            {
                if (input[candidate + best] == input[at + best])
                {
                    int length = 0;
                    while (length < longest && input[candidate + length] == input[at + length])
                        length++;
                    if (length > best)
                    {
                        best = length;
                        distance = at - candidate;
                        if (length == longest)
                            break;
                    }
                }
                candidate = previous[candidate & WindowMask];
            }
            return distance == 0 ? 0 : best;
        }

        /// <summary>Every place before <paramref name="end"/> can be found by its three bytes.</summary>
        private void IndexUpTo(int end)
        {
            int last = Math.Min(end, input.Length - MinMatch + 1);
            for (; indexed < last; indexed++)
            {
                int hash = Hash(indexed);
                previous[indexed & WindowMask] = head[hash];
                head[hash] = indexed;
            }
        }

        private int Hash(int at)
        {
            uint bytes = (uint)(input[at] | input[at + 1] << 8 | input[at + 2] << 16);
            return (int)(bytes * 2654435761u >> (32 - HashBits));
        }

        // ------------------------------------------------------------------ blocks

        private void WriteBlock(bool last)
        {
            var literalCounts = new int[LiteralCodes];
            var distanceCounts = new int[DistanceCodes];
            literalCounts[EndOfBlock] = 1;
            for (int i = 0; i < symbolCount; i++)
            {
                if (distances[i] == 0)
                {
                    literalCounts[symbols[i]]++;
                    continue;
                }
                literalCounts[EndOfBlock + 1 + IndexIn(LengthBase, symbols[i] - EndOfBlock)]++;
                distanceCounts[IndexIn(DistanceBase, distances[i])]++;
            }
            int[] literalBits = CodeLengths(literalCounts, MaxCodeBits);
            int[] distanceBits = CodeLengths(distanceCounts, MaxCodeBits);
            Put(last ? 1u : 0u, 1);
            Put(2, 2);
            WriteCodeLengths(literalBits, distanceBits);

            uint[] literalCodes = Codes(literalBits);
            uint[] distanceCodes = Codes(distanceBits);
            for (int i = 0; i < symbolCount; i++)
            {
                if (distances[i] == 0)
                {
                    Put(literalCodes[symbols[i]], literalBits[symbols[i]]);
                    continue;
                }
                int length = symbols[i] - EndOfBlock;
                int code = IndexIn(LengthBase, length);
                Put(literalCodes[EndOfBlock + 1 + code], literalBits[EndOfBlock + 1 + code]);
                Put((uint)(length - LengthBase[code]), LengthExtra[code]);
                code = IndexIn(DistanceBase, distances[i]);
                Put(distanceCodes[code], distanceBits[code]);
                Put((uint)(distances[i] - DistanceBase[code]), DistanceExtra[code]);
            }
            Put(literalCodes[EndOfBlock], literalBits[EndOfBlock]);
            symbolCount = 0;
        }

        /// <summary>The last code whose base is not above <paramref name="value"/>.</summary>
        private static int IndexIn(int[] bases, int value)
        {
            int low = 0, high = bases.Length - 1;
            while (low < high)
            {
                int middle = (low + high + 1) >> 1;
                if (bases[middle] <= value)
                    low = middle;
                else
                    high = middle - 1;
            }
            return low;
        }

        private void WriteCodeLengths(int[] literalBits, int[] distanceBits)
        {
            int literals = UsedCodes(literalBits, 257);
            int used = UsedCodes(distanceBits, 1);
            var all = new int[literals + used];
            Array.Copy(literalBits, 0, all, 0, literals);
            Array.Copy(distanceBits, 0, all, literals, used);

            // 16 repeats the length before it 3 to 6 times, 17 and 18 repeat zero 3 to 10 and 11 to 138 times.
            var codes = new int[all.Length];
            var extras = new int[all.Length];
            var counts = new int[LengthCodes];
            int count = 0;
            for (int i = 0; i < all.Length;)
            {
                int run = 1;
                while (i + run < all.Length && all[i + run] == all[i])
                    run++;
                int code = all[i], extra = 0;
                if (code == 0 && run >= 3)
                {
                    run = Math.Min(run, 138);
                    code = run <= 10 ? 17 : 18;
                    extra = run - (run <= 10 ? 3 : 11);
                }
                else if (i > 0 && all[i - 1] == code && run >= 3)
                {
                    run = Math.Min(run, 6);
                    code = 16;
                    extra = run - 3;
                }
                else
                    run = 1;
                codes[count] = code;
                extras[count++] = extra;
                counts[code]++;
                i += run;
            }

            int[] bits = CodeLengths(counts, MaxLengthCodeBits);
            int named = LengthCodes;
            while (named > 4 && bits[LengthCodeOrder[named - 1]] == 0)
                named--;
            Put((uint)(literals - 257), 5);
            Put((uint)(used - 1), 5);
            Put((uint)(named - 4), 4);
            for (int i = 0; i < named; i++)
                Put((uint)bits[LengthCodeOrder[i]], 3);
            uint[] lengthCodes = Codes(bits);
            for (int i = 0; i < count; i++)
            {
                Put(lengthCodes[codes[i]], bits[codes[i]]);
                if (codes[i] >= 16)
                    Put((uint)extras[i], codes[i] == 16 ? 2 : codes[i] == 17 ? 3 : 7);
            }
        }

        private static int UsedCodes(int[] bits, int least)
        {
            int used = bits.Length;
            while (used > least && bits[used - 1] == 0)
                used--;
            return used;
        }

        // ------------------------------------------------------------------ Huffman codes

        /// <summary>
        /// The length of every symbol's code, 0 for one that does not occur. Two codes at least, so
        /// that the code is complete, which every inflater accepts. Equal counts are ordered by
        /// symbol: nothing is left to a sort's own choice.
        /// </summary>
        private static int[] CodeLengths(int[] counts, int maxBits)
        {
            var order = new int[counts.Length];
            var weights = new int[counts.Length];
            int used = 0;
            for (int s = 0; s < counts.Length; s++)
            {
                weights[s] = counts[s];
                if (counts[s] > 0)
                    used++;
            }
            for (int s = 0; used < 2; s++)
            {
                if (weights[s] != 0)
                    continue;
                weights[s] = 1;
                used++;
            }
            while (true)
            {
                int n = 0;
                for (int s = 0; s < weights.Length; s++)
                {
                    if (weights[s] > 0)
                        order[n++] = s;
                }
                int[] byWeight = weights;
                Array.Sort(order, 0, n, System.Collections.Generic.Comparer<int>.Create((a, b) =>
                    byWeight[a] != byWeight[b] ? byWeight[a].CompareTo(byWeight[b]) : a.CompareTo(b)));
                int[] bits = TreeDepths(order, n, weights);
                int deepest = 0;
                foreach (int b in bits)
                    deepest = Math.Max(deepest, b);
                if (deepest <= maxBits)
                    return bits;
                // Flatter weights give a flatter tree, and equal ones a depth no alphabet here exceeds.
                for (int s = 0; s < weights.Length; s++)
                    weights[s] = (weights[s] + 1) >> 1;
            }
        }

        /// <summary>Huffman's tree over the sorted symbols: the leaves and the joined nodes are two
        /// queues that are each in order already.</summary>
        private static int[] TreeDepths(int[] order, int n, int[] weights)
        {
            var parent = new int[2 * n - 1];
            var weight = new long[2 * n - 1];
            for (int i = 0; i < n; i++)
                weight[i] = weights[order[i]];
            int leaf = 0, joined = n;
            for (int node = n; node < 2 * n - 1; node++)
            {
                for (int side = 0; side < 2; side++)
                {
                    int least = leaf < n && (joined >= node || weight[leaf] <= weight[joined]) ? leaf++ : joined++;
                    weight[node] += weight[least];
                    parent[least] = node;
                }
            }
            var depth = new int[2 * n - 1];
            for (int node = 2 * n - 3; node >= 0; node--)
                depth[node] = depth[parent[node]] + 1;
            var bits = new int[weights.Length];
            for (int i = 0; i < n; i++)
                bits[order[i]] = depth[i];
            return bits;
        }

        /// <summary>The canonical codes of RFC 1951 3.2.2, each turned round: a code goes out highest bit first.</summary>
        private static uint[] Codes(int[] bits)
        {
            var perLength = new int[MaxCodeBits + 1];
            foreach (int b in bits)
                perLength[b]++;
            perLength[0] = 0;
            var next = new uint[MaxCodeBits + 2];
            for (int b = 1; b <= MaxCodeBits; b++)
                next[b + 1] = (next[b] + (uint)perLength[b]) << 1;
            var codes = new uint[bits.Length];
            for (int s = 0; s < bits.Length; s++)
            {
                if (bits[s] == 0)
                    continue;
                uint code = next[bits[s]]++;
                for (int i = 0; i < bits[s]; i++, code >>= 1)
                    codes[s] = codes[s] << 1 | code & 1;
            }
            return codes;
        }

        // ------------------------------------------------------------------ bits

        private void Put(uint value, int bits)
        {
            bitBuffer |= value << bitCount;
            bitCount += bits;
            while (bitCount >= 8)
                FlushByte();
        }

        private void FlushByte()
        {
            if (outputLength == output.Length)
                Array.Resize(ref output, output.Length * 2);
            output[outputLength++] = (byte)bitBuffer;
            bitBuffer >>= 8;
            bitCount -= 8;
        }
    }
}
