using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;

namespace Parsek
{
    /// <summary>
    /// The point-list encoding of the PSK0 format-2 trajectory body
    /// (docs/dev/design-recorder-format-step.md section 5.2). Pure and lossless: every value is
    /// handled as its raw bit pattern, so NaN payloads, signed zeros, infinities and denormals
    /// survive, and nothing reads time spacing (a list may have gaps, repeats or unsorted ut).
    ///
    /// <para>Layout: int32 n (0: nothing follows); byte constMask (bit0 body, bit1 funds, bit2
    /// science, bit3 reputation, bit4 ground clearance, bit5 flags; bits 6-7 must be 0); the
    /// value of each constant column once, in bit order; then the columns in the fixed order
    /// ut, lat, lon, alt, rotX..rotW, velX..velZ, body, funds, science, reputation, clearance,
    /// flags, skipping the constant ones. A column is constant when all n values share one bit
    /// pattern. Each stored column is predicted (first-order delta for ut, second-order for
    /// lat / lon / alt / rotation / velocity, none for the rest; all modulo 2^w) and then byte
    /// shuffled: w/8 planes of n bytes, plane j holding byte j (little-endian) of every value.</para>
    ///
    /// <para>The wire format is frozen once a file exists: a change here is a new format number,
    /// never an edit.</para>
    /// </summary>
    internal static class TrajectoryColumnCodec
    {
        internal const byte ConstBody = 1 << 0;
        internal const byte ConstFunds = 1 << 1;
        internal const byte ConstScience = 1 << 2;
        internal const byte ConstReputation = 1 << 3;
        internal const byte ConstClearance = 1 << 4;
        internal const byte ConstFlags = 1 << 5;
        internal const byte ConstMaskKnownBits = 0x3F;

        // Column ids in wire order.
        internal const int ColUt = 0;
        internal const int ColLat = 1;
        internal const int ColLon = 2;
        internal const int ColAlt = 3;
        internal const int ColRotX = 4;
        internal const int ColRotY = 5;
        internal const int ColRotZ = 6;
        internal const int ColRotW = 7;
        internal const int ColVelX = 8;
        internal const int ColVelY = 9;
        internal const int ColVelZ = 10;
        internal const int ColBody = 11;
        internal const int ColFunds = 12;
        internal const int ColScience = 13;
        internal const int ColReputation = 14;
        internal const int ColClearance = 15;
        internal const int ColFlags = 16;
        internal const int ColumnCount = 17;
        internal const int FirstElidableColumn = ColBody;

        internal const int PredictorNone = 0;
        internal const int PredictorDelta1 = 1;
        internal const int PredictorDelta2 = 2;

        /// <summary>Bytes a point occupies at least: the columns that are never elided
        /// (ut, lat, lon, alt as 8 bytes, rotation and velocity as 4).</summary>
        internal const int MinBytesPerPoint = 4 * 8 + 7 * 4;

        [StructLayout(LayoutKind.Explicit)]
        private struct FloatBits
        {
            [FieldOffset(0)] public float F;
            [FieldOffset(0)] public uint U;
        }

        internal static uint SingleToBits(float value)
        {
            var b = new FloatBits { F = value };
            return b.U;
        }

        internal static float BitsToSingle(uint bits)
        {
            var b = new FloatBits { U = bits };
            return b.F;
        }

        internal static ulong DoubleToBits(double value)
        {
            return unchecked((ulong)BitConverter.DoubleToInt64Bits(value));
        }

        internal static double BitsToDouble(ulong bits)
        {
            return BitConverter.Int64BitsToDouble(unchecked((long)bits));
        }

        /// <summary>Width of a column in bytes.</summary>
        internal static int ColumnWidth(int column)
        {
            switch (column)
            {
                case ColUt:
                case ColLat:
                case ColLon:
                case ColAlt:
                case ColFunds:
                case ColClearance:
                    return 8;
                case ColFlags:
                    return 1;
                default:
                    return 4;
            }
        }

        internal static int ColumnPredictor(int column)
        {
            if (column == ColUt)
                return PredictorDelta1;
            if (column >= ColLat && column <= ColVelZ)
                return PredictorDelta2;
            return PredictorNone;
        }

        /// <summary>The constMask bit of an elidable column, 0 for the others.</summary>
        internal static byte ColumnConstBit(int column)
        {
            if (column < FirstElidableColumn || column >= ColumnCount)
                return 0;
            return (byte)(1 << (column - FirstElidableColumn));
        }

        internal static ulong WidthMask(int widthBytes)
        {
            return widthBytes >= 8 ? ulong.MaxValue : (1UL << (widthBytes * 8)) - 1UL;
        }

        /// <summary>Raw bit pattern of one column of one point. The body column is the string
        /// table index the caller's <paramref name="bodyIndex"/> returns.</summary>
        internal static ulong ExtractBits(TrajectoryPoint pt, int column, Func<string, int> bodyIndex)
        {
            switch (column)
            {
                case ColUt: return DoubleToBits(pt.ut);
                case ColLat: return DoubleToBits(pt.latitude);
                case ColLon: return DoubleToBits(pt.longitude);
                case ColAlt: return DoubleToBits(pt.altitude);
                case ColRotX: return SingleToBits(pt.rotation.x);
                case ColRotY: return SingleToBits(pt.rotation.y);
                case ColRotZ: return SingleToBits(pt.rotation.z);
                case ColRotW: return SingleToBits(pt.rotation.w);
                case ColVelX: return SingleToBits(pt.velocity.x);
                case ColVelY: return SingleToBits(pt.velocity.y);
                case ColVelZ: return SingleToBits(pt.velocity.z);
                case ColBody: return unchecked((uint)bodyIndex(pt.bodyName));
                case ColFunds: return DoubleToBits(pt.funds);
                case ColScience: return SingleToBits(pt.science);
                case ColReputation: return SingleToBits(pt.reputation);
                case ColClearance: return DoubleToBits(pt.recordedGroundClearance);
                case ColFlags: return pt.flags;
                default: throw new ArgumentOutOfRangeException(nameof(column));
            }
        }

        /// <summary>Stores one column's bit pattern into a point (the inverse of
        /// <see cref="ExtractBits"/>). The body is resolved by the caller.</summary>
        internal static void AssignBits(ref TrajectoryPoint pt, int column, ulong bits)
        {
            switch (column)
            {
                case ColUt: pt.ut = BitsToDouble(bits); break;
                case ColLat: pt.latitude = BitsToDouble(bits); break;
                case ColLon: pt.longitude = BitsToDouble(bits); break;
                case ColAlt: pt.altitude = BitsToDouble(bits); break;
                case ColRotX: pt.rotation.x = BitsToSingle((uint)bits); break;
                case ColRotY: pt.rotation.y = BitsToSingle((uint)bits); break;
                case ColRotZ: pt.rotation.z = BitsToSingle((uint)bits); break;
                case ColRotW: pt.rotation.w = BitsToSingle((uint)bits); break;
                case ColVelX: pt.velocity.x = BitsToSingle((uint)bits); break;
                case ColVelY: pt.velocity.y = BitsToSingle((uint)bits); break;
                case ColVelZ: pt.velocity.z = BitsToSingle((uint)bits); break;
                case ColFunds: pt.funds = BitsToDouble(bits); break;
                case ColScience: pt.science = BitsToSingle((uint)bits); break;
                case ColReputation: pt.reputation = BitsToSingle((uint)bits); break;
                case ColClearance: pt.recordedGroundClearance = BitsToDouble(bits); break;
                case ColFlags: pt.flags = (byte)bits; break;
                default: throw new ArgumentOutOfRangeException(nameof(column));
            }
        }

        /// <summary>Applies a column's predictor in place (values become residuals).</summary>
        internal static void Predict(ulong[] values, int n, int predictor, int widthBytes)
        {
            ulong mask = WidthMask(widthBytes);
            unchecked
            {
                if (predictor == PredictorDelta1)
                {
                    for (int k = n - 1; k >= 1; k--)
                        values[k] = (values[k] - values[k - 1]) & mask;
                }
                else if (predictor == PredictorDelta2)
                {
                    for (int k = n - 1; k >= 2; k--)
                        values[k] = (values[k] - 2UL * values[k - 1] + values[k - 2]) & mask;
                    if (n >= 2)
                        values[1] = (values[1] - values[0]) & mask;
                }
            }
        }

        /// <summary>Inverts <see cref="Predict"/> in place.</summary>
        internal static void Unpredict(ulong[] values, int n, int predictor, int widthBytes)
        {
            ulong mask = WidthMask(widthBytes);
            unchecked
            {
                if (predictor == PredictorDelta2)
                {
                    for (int k = 2; k < n; k++)
                        values[k] = (values[k] + values[k - 1]) & mask;
                }
                if (predictor == PredictorDelta1 || predictor == PredictorDelta2)
                {
                    for (int k = 1; k < n; k++)
                        values[k] = (values[k] + values[k - 1]) & mask;
                }
            }
        }

        /// <summary>Byte shuffle: plane j of <paramref name="output"/> (n bytes at j * n) holds
        /// byte j of every value.</summary>
        internal static void Shuffle(ulong[] values, int n, int widthBytes, byte[] output)
        {
            for (int j = 0; j < widthBytes; j++)
            {
                int shift = j * 8;
                int planeStart = j * n;
                for (int k = 0; k < n; k++)
                    output[planeStart + k] = (byte)(values[k] >> shift);
            }
        }

        internal static void Unshuffle(byte[] input, int n, int widthBytes, ulong[] values)
        {
            for (int k = 0; k < n; k++)
                values[k] = 0;
            for (int j = 0; j < widthBytes; j++)
            {
                int shift = j * 8;
                int planeStart = j * n;
                for (int k = 0; k < n; k++)
                    values[k] |= (ulong)input[planeStart + k] << shift;
            }
        }

        // ------------------------------------------------------------------ write

        /// <summary>Writes one point list. <paramref name="bodyIndex"/> maps a body name to its
        /// string table index (and throws for a name the table lacks, as v1 does).</summary>
        internal static void Write(BinaryWriter writer, List<TrajectoryPoint> points, Func<string, int> bodyIndex)
        {
            int n = points?.Count ?? 0;
            writer.Write(n);
            if (n == 0)
                return;

            var values = new ulong[n];
            byte mask = 0;
            for (int c = FirstElidableColumn; c < ColumnCount; c++)
            {
                FillColumn(points, c, bodyIndex, values);
                if (IsConstant(values, n))
                    mask |= ColumnConstBit(c);
            }

            writer.Write(mask);
            for (int c = FirstElidableColumn; c < ColumnCount; c++)
            {
                if ((mask & ColumnConstBit(c)) != 0)
                    WriteRawValue(writer, ExtractBits(points[0], c, bodyIndex), ColumnWidth(c));
            }

            var planes = new byte[n * 8];
            for (int c = 0; c < ColumnCount; c++)
            {
                if ((mask & ColumnConstBit(c)) != 0)
                    continue;
                int width = ColumnWidth(c);
                FillColumn(points, c, bodyIndex, values);
                Predict(values, n, ColumnPredictor(c), width);
                Shuffle(values, n, width, planes);
                writer.Write(planes, 0, n * width);
            }
        }

        private static void FillColumn(
            List<TrajectoryPoint> points, int column, Func<string, int> bodyIndex, ulong[] values)
        {
            for (int k = 0; k < points.Count; k++)
                values[k] = ExtractBits(points[k], column, bodyIndex);
        }

        private static bool IsConstant(ulong[] values, int n)
        {
            for (int k = 1; k < n; k++)
            {
                if (values[k] != values[0])
                    return false;
            }
            return true;
        }

        private static void WriteRawValue(BinaryWriter writer, ulong bits, int widthBytes)
        {
            switch (widthBytes)
            {
                case 8: writer.Write(bits); break;
                case 4: writer.Write((uint)bits); break;
                default: writer.Write((byte)bits); break;
            }
        }

        private static ulong ReadRawValue(BinaryReader reader, int widthBytes)
        {
            switch (widthBytes)
            {
                case 8: return reader.ReadUInt64();
                case 4: return reader.ReadUInt32();
                default: return reader.ReadByte();
            }
        }

        // ------------------------------------------------------------------ read

        /// <summary>Reads one point list into <paramref name="points"/> (appended).
        /// <paramref name="bodyName"/> maps a string table index to its name and throws
        /// <see cref="InvalidDataException"/> for an index out of range. Throws
        /// <see cref="InvalidDataException"/> for a negative or impossible count or unknown mask
        /// bits and <see cref="EndOfStreamException"/> when the stream ends early.</summary>
        internal static void Read(BinaryReader reader, List<TrajectoryPoint> points, Func<int, string> bodyName)
        {
            int n = ReadPointCount(reader);
            if (n == 0)
                return;

            byte mask = reader.ReadByte();
            if ((mask & ~ConstMaskKnownBits) != 0)
                throw new InvalidDataException("point-list const mask has unknown bits: 0x" + mask.ToString("X2"));

            var constants = new ulong[ColumnCount];
            for (int c = FirstElidableColumn; c < ColumnCount; c++)
            {
                if ((mask & ColumnConstBit(c)) != 0)
                    constants[c] = ReadRawValue(reader, ColumnWidth(c));
            }

            var result = new TrajectoryPoint[n];
            var values = new ulong[n];
            for (int c = 0; c < ColumnCount; c++)
            {
                if ((mask & ColumnConstBit(c)) != 0)
                {
                    AssignConstant(result, c, constants[c], bodyName);
                    continue;
                }

                ReadColumn(reader, c, n, values);
                AssignColumn(result, c, values, bodyName);
            }

            points.AddRange(result);
        }

        private static int ReadPointCount(BinaryReader reader)
        {
            int n = reader.ReadInt32();
            if (n < 0)
                throw new InvalidDataException("point-list count negative: " + n);
            if (n == 0)
                return 0;
            long remaining = reader.BaseStream.Length - reader.BaseStream.Position;
            long maxPossible = (remaining - 1) / MinBytesPerPoint;
            if (n > maxPossible)
                throw new InvalidDataException(
                    "point-list count " + n + " exceeds remaining-bytes-based bound " + maxPossible +
                    " (remaining=" + remaining + ", minBytesPerPoint=" + MinBytesPerPoint + ")");
            return n;
        }

        private static void ReadColumn(BinaryReader reader, int column, int n, ulong[] values)
        {
            int width = ColumnWidth(column);
            int byteCount = n * width;
            byte[] planes = reader.ReadBytes(byteCount);
            if (planes.Length != byteCount)
                throw new EndOfStreamException(
                    "point-list column " + column + " needs " + byteCount + " bytes, " + planes.Length + " left");
            Unshuffle(planes, n, width, values);
            Unpredict(values, n, ColumnPredictor(column), width);
        }

        private static void AssignConstant(TrajectoryPoint[] result, int column, ulong bits, Func<int, string> bodyName)
        {
            if (column == ColBody)
            {
                string name = bodyName(unchecked((int)(uint)bits));
                for (int k = 0; k < result.Length; k++)
                    result[k].bodyName = name;
                return;
            }

            for (int k = 0; k < result.Length; k++)
                AssignBits(ref result[k], column, bits);
        }

        private static void AssignColumn(TrajectoryPoint[] result, int column, ulong[] values, Func<int, string> bodyName)
        {
            if (column == ColBody)
            {
                for (int k = 0; k < result.Length; k++)
                    result[k].bodyName = bodyName(unchecked((int)(uint)values[k]));
                return;
            }

            for (int k = 0; k < result.Length; k++)
                AssignBits(ref result[k], column, values[k]);
        }
    }
}
