using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The PSK0 format-2 point-list encoding (design-recorder-format-step.md 5.2): bit-exact
    /// round trips over every predictor, every constant-mask combination, special float values,
    /// tiny lists and unsorted / repeated ut, plus the wire layout itself.
    /// </summary>
    public class TrajectoryColumnCodecTests
    {
        private static readonly string[] Bodies = { "Kerbin", "Mun", "Minmus", "Duna" };

        private static int BodyIndex(string name)
        {
            int index = Array.IndexOf(Bodies, name);
            if (index < 0)
                throw new InvalidOperationException("unknown body " + name);
            return index;
        }

        private static string BodyName(int index)
        {
            if (index < 0 || index >= Bodies.Length)
                throw new InvalidDataException("String table index out of range: " + index);
            return Bodies[index];
        }

        private static byte[] Encode(List<TrajectoryPoint> points)
        {
            using (var stream = new MemoryStream())
            using (var writer = new BinaryWriter(stream, Encoding.UTF8))
            {
                TrajectoryColumnCodec.Write(writer, points, BodyIndex);
                writer.Flush();
                return stream.ToArray();
            }
        }

        private static List<TrajectoryPoint> Decode(byte[] bytes, out long consumed)
        {
            var result = new List<TrajectoryPoint>();
            using (var stream = new MemoryStream(bytes))
            using (var reader = new BinaryReader(stream, Encoding.UTF8))
            {
                TrajectoryColumnCodec.Read(reader, result, BodyName);
                consumed = stream.Position;
            }
            return result;
        }

        private static void AssertRoundTrip(List<TrajectoryPoint> points)
        {
            byte[] bytes = Encode(points);
            List<TrajectoryPoint> decoded = Decode(bytes, out long consumed);
            Assert.Equal(bytes.Length, consumed);
            int expected = points?.Count ?? 0;
            Assert.Equal(expected, decoded.Count);
            for (int i = 0; i < expected; i++)
                Assert.True(TrajectorySidecarV2.PointBitsEqual(points[i], decoded[i]), "point " + i + " differs");
        }

        private static double D(ulong bits) => TrajectoryColumnCodec.BitsToDouble(bits);
        private static float F(uint bits) => TrajectoryColumnCodec.BitsToSingle(bits);

        private static TrajectoryPoint RandomPoint(System.Random rng, bool rawBits)
        {
            if (rawBits)
            {
                return new TrajectoryPoint
                {
                    ut = D(NextULong(rng)),
                    latitude = D(NextULong(rng)),
                    longitude = D(NextULong(rng)),
                    altitude = D(NextULong(rng)),
                    rotation = new Quaternion(F(NextUInt(rng)), F(NextUInt(rng)), F(NextUInt(rng)), F(NextUInt(rng))),
                    velocity = new Vector3(F(NextUInt(rng)), F(NextUInt(rng)), F(NextUInt(rng))),
                    bodyName = Bodies[rng.Next(Bodies.Length)],
                    funds = D(NextULong(rng)),
                    science = F(NextUInt(rng)),
                    reputation = F(NextUInt(rng)),
                    recordedGroundClearance = D(NextULong(rng)),
                    flags = (byte)rng.Next(256)
                };
            }

            return new TrajectoryPoint
            {
                ut = 1000.0 + rng.NextDouble() * 100.0,
                latitude = rng.NextDouble() * 180.0 - 90.0,
                longitude = rng.NextDouble() * 360.0 - 180.0,
                altitude = rng.NextDouble() * 70000.0,
                rotation = new Quaternion((float)rng.NextDouble(), (float)rng.NextDouble(), (float)rng.NextDouble(), (float)rng.NextDouble()),
                velocity = new Vector3((float)rng.NextDouble() * 100f, (float)rng.NextDouble(), (float)rng.NextDouble()),
                bodyName = "Kerbin",
                funds = 12345.0,
                science = 2.5f,
                reputation = 7f,
                recordedGroundClearance = double.NaN,
                flags = 0
            };
        }

        private static ulong NextULong(System.Random rng)
        {
            var buffer = new byte[8];
            rng.NextBytes(buffer);
            return BitConverter.ToUInt64(buffer, 0);
        }

        private static uint NextUInt(System.Random rng)
        {
            var buffer = new byte[4];
            rng.NextBytes(buffer);
            return BitConverter.ToUInt32(buffer, 0);
        }

        private static List<TrajectoryPoint> SmoothTrack(int n)
        {
            var points = new List<TrajectoryPoint>();
            for (int i = 0; i < n; i++)
            {
                double t = i * 0.02;
                points.Add(new TrajectoryPoint
                {
                    ut = 17000.0 + t,
                    latitude = -0.0972 + 0.0001 * t,
                    longitude = -74.5575 + 0.0002 * t * t,
                    altitude = 77.0 + 50.0 * t,
                    rotation = new Quaternion(0.1f, 0.2f + 0.001f * i, 0.3f, 0.9f),
                    velocity = new Vector3(0f, 145f + 0.1f * i, 0f),
                    bodyName = "Kerbin",
                    funds = 31000.0,
                    science = 2.5f,
                    reputation = 1f,
                    recordedGroundClearance = double.NaN,
                    flags = 0
                });
            }
            return points;
        }

        [Fact]
        public void Write_EmptyOrNullList_WritesOnlyAZeroCount()
        {
            Assert.Equal(new byte[] { 0, 0, 0, 0 }, Encode(null));
            Assert.Equal(new byte[] { 0, 0, 0, 0 }, Encode(new List<TrajectoryPoint>()));
            AssertRoundTrip(new List<TrajectoryPoint>());
        }

        [Theory]
        [InlineData(1)]
        [InlineData(2)]
        [InlineData(3)]
        public void RoundTrip_TinyLists_RawBitPatterns(int n)
        {
            for (int seed = 0; seed < 50; seed++)
            {
                var rng = new System.Random(seed * 31 + n);
                var points = new List<TrajectoryPoint>();
                for (int i = 0; i < n; i++)
                    points.Add(RandomPoint(rng, rawBits: true));
                AssertRoundTrip(points);
            }
        }

        [Fact]
        public void RoundTrip_RandomLists_RawAndPhysical()
        {
            for (int seed = 0; seed < 20; seed++)
            {
                var rng = new System.Random(seed);
                int n = 4 + rng.Next(500);
                var raw = new List<TrajectoryPoint>();
                var physical = new List<TrajectoryPoint>();
                for (int i = 0; i < n; i++)
                {
                    raw.Add(RandomPoint(rng, rawBits: true));
                    physical.Add(RandomPoint(rng, rawBits: false));
                }
                AssertRoundTrip(raw);
                AssertRoundTrip(physical);
            }
        }

        [Fact]
        public void RoundTrip_SmoothTrack_Exact()
        {
            AssertRoundTrip(SmoothTrack(1000));
        }

        [Fact]
        public void RoundTrip_SpecialValues_SurviveInEveryColumn()
        {
            double[] doubles =
            {
                D(0x7FF0000000000001UL), // signalling NaN with a payload
                D(0xFFF8000000000123UL), // negative quiet NaN with a payload
                double.NaN, 0.0, -0.0, double.PositiveInfinity, double.NegativeInfinity,
                double.Epsilon, -double.Epsilon, D(0x000FFFFFFFFFFFFFUL), double.MaxValue, double.MinValue
            };
            float[] floats =
            {
                F(0x7F800001u), F(0xFFC00123u), float.NaN, 0f, -0f, float.PositiveInfinity,
                float.NegativeInfinity, F(0x00000001u), F(0x807FFFFFu), float.MaxValue, float.MinValue, 1f
            };

            var points = new List<TrajectoryPoint>();
            for (int i = 0; i < doubles.Length; i++)
            {
                double d = doubles[i];
                float f = floats[i % floats.Length];
                points.Add(new TrajectoryPoint
                {
                    ut = d, latitude = d, longitude = doubles[(i + 3) % doubles.Length], altitude = d,
                    rotation = new Quaternion(f, -f, f, floats[(i + 5) % floats.Length]),
                    velocity = new Vector3(f, f, floats[(i + 1) % floats.Length]),
                    bodyName = Bodies[i % Bodies.Length],
                    funds = d, science = f, reputation = floats[(i + 2) % floats.Length],
                    recordedGroundClearance = doubles[(i + 7) % doubles.Length],
                    flags = (byte)(i * 37)
                });
            }

            AssertRoundTrip(points);

            // Each special value alone as a constant column too.
            for (int i = 0; i < doubles.Length; i++)
            {
                var constant = new List<TrajectoryPoint>();
                for (int k = 0; k < 4; k++)
                {
                    constant.Add(new TrajectoryPoint
                    {
                        ut = k, funds = doubles[i], recordedGroundClearance = doubles[i],
                        science = floats[i % floats.Length], reputation = floats[i % floats.Length],
                        bodyName = "Mun", flags = 3
                    });
                }
                AssertRoundTrip(constant);
            }
        }

        [Fact]
        public void RoundTrip_SignedZeroAndNaNPayloadAreNotCollapsedByConstantDetection()
        {
            // +0 and -0 compare equal and NaN != NaN under ==; the constant test reads bits.
            var points = new List<TrajectoryPoint>
            {
                new TrajectoryPoint { ut = 1, funds = 0.0, science = 0f, recordedGroundClearance = D(0x7FF8000000000001UL), bodyName = "Kerbin" },
                new TrajectoryPoint { ut = 2, funds = -0.0, science = -0f, recordedGroundClearance = D(0x7FF8000000000002UL), bodyName = "Kerbin" },
            };
            byte[] bytes = Encode(points);
            byte mask = bytes[4];
            Assert.Equal(0, mask & TrajectoryColumnCodec.ConstFunds);
            Assert.Equal(0, mask & TrajectoryColumnCodec.ConstScience);
            Assert.Equal(0, mask & TrajectoryColumnCodec.ConstClearance);
            AssertRoundTrip(points);
        }

        [Fact]
        public void ConstMask_EveryCombination_IsDetectedAndRoundTrips()
        {
            var rng = new System.Random(7);
            for (int mask = 0; mask < 64; mask++)
            {
                var points = new List<TrajectoryPoint>();
                for (int i = 0; i < 6; i++)
                {
                    var pt = RandomPoint(rng, rawBits: true);
                    // A varying column changes at every point; a constant one never does.
                    pt.bodyName = (mask & TrajectoryColumnCodec.ConstBody) != 0 ? "Duna" : Bodies[i % Bodies.Length];
                    pt.funds = (mask & TrajectoryColumnCodec.ConstFunds) != 0 ? 5.0 : i;
                    pt.science = (mask & TrajectoryColumnCodec.ConstScience) != 0 ? 6f : i;
                    pt.reputation = (mask & TrajectoryColumnCodec.ConstReputation) != 0 ? 7f : i;
                    pt.recordedGroundClearance = (mask & TrajectoryColumnCodec.ConstClearance) != 0 ? double.NaN : i;
                    pt.flags = (byte)((mask & TrajectoryColumnCodec.ConstFlags) != 0 ? 9 : i);
                    points.Add(pt);
                }

                byte[] bytes = Encode(points);
                Assert.Equal((byte)mask, bytes[4]);
                AssertRoundTrip(points);
            }
        }

        [Fact]
        public void RoundTrip_SingleRepeatedPoint_ElidesEveryElidableColumn()
        {
            var pt = SmoothTrack(1)[0];
            var points = new List<TrajectoryPoint> { pt, pt, pt, pt, pt };
            byte[] bytes = Encode(points);
            Assert.Equal(TrajectoryColumnCodec.ConstMaskKnownBits, bytes[4]);
            // count + mask + constants (4 + 8 + 4 + 4 + 8 + 1) + non-elidable columns.
            Assert.Equal(4 + 1 + 29 + 5 * TrajectoryColumnCodec.MinBytesPerPoint, bytes.Length);
            AssertRoundTrip(points);
        }

        [Fact]
        public void RoundTrip_UnsortedRepeatedAndGappedUt_NoDensityAssumption()
        {
            double[] uts = { 100, 100, 99.5, 1e9, -5, 100, 100.02, double.NaN, 3, 3, 3 };
            var points = new List<TrajectoryPoint>();
            for (int i = 0; i < uts.Length; i++)
            {
                var pt = SmoothTrack(uts.Length)[i];
                pt.ut = uts[i];
                points.Add(pt);
            }
            AssertRoundTrip(points);
        }

        [Theory]
        [InlineData(TrajectoryColumnCodec.PredictorNone, 8)]
        [InlineData(TrajectoryColumnCodec.PredictorDelta1, 8)]
        [InlineData(TrajectoryColumnCodec.PredictorDelta2, 8)]
        [InlineData(TrajectoryColumnCodec.PredictorNone, 4)]
        [InlineData(TrajectoryColumnCodec.PredictorDelta1, 4)]
        [InlineData(TrajectoryColumnCodec.PredictorDelta2, 4)]
        [InlineData(TrajectoryColumnCodec.PredictorNone, 1)]
        public void Predictor_InverseIsExact_ModuloWidth(int predictor, int width)
        {
            var rng = new System.Random(predictor * 10 + width);
            ulong mask = TrajectoryColumnCodec.WidthMask(width);
            for (int n = 0; n <= 6; n++)
            {
                for (int trial = 0; trial < 50; trial++)
                {
                    var values = new ulong[n];
                    for (int k = 0; k < n; k++)
                        values[k] = NextULong(rng) & mask;
                    if (trial == 0 && n > 0)
                    {
                        values[0] = mask; // wrap-around at the top of the range
                    }
                    var original = (ulong[])values.Clone();
                    TrajectoryColumnCodec.Predict(values, n, predictor, width);
                    for (int k = 0; k < n; k++)
                        Assert.Equal(0UL, values[k] & ~mask);
                    TrajectoryColumnCodec.Unpredict(values, n, predictor, width);
                    Assert.Equal(original, values);
                }
            }
        }

        [Fact]
        public void Predictor_Delta2_ResidualsMatchTheDesignFormula()
        {
            var values = new ulong[] { 10, 13, 19, 30 };
            TrajectoryColumnCodec.Predict(values, 4, TrajectoryColumnCodec.PredictorDelta2, 8);
            // e0 = x0, e1 = x1 - x0, ek = xk - 2 x(k-1) + x(k-2)
            Assert.Equal(new ulong[] { 10, 3, 3, 5 }, values);

            var ut = new ulong[] { 10, 13, 19, 30 };
            TrajectoryColumnCodec.Predict(ut, 4, TrajectoryColumnCodec.PredictorDelta1, 8);
            Assert.Equal(new ulong[] { 10, 3, 6, 11 }, ut);
        }

        [Fact]
        public void ColumnTable_OrderWidthsAndPredictors_AreTheWireContract()
        {
            int[] widths = { 8, 8, 8, 8, 4, 4, 4, 4, 4, 4, 4, 4, 8, 4, 4, 8, 1 };
            int[] predictors = { 1, 2, 2, 2, 2, 2, 2, 2, 2, 2, 2, 0, 0, 0, 0, 0, 0 };
            Assert.Equal(TrajectoryColumnCodec.ColumnCount, widths.Length);
            for (int c = 0; c < TrajectoryColumnCodec.ColumnCount; c++)
            {
                Assert.Equal(widths[c], TrajectoryColumnCodec.ColumnWidth(c));
                Assert.Equal(predictors[c], TrajectoryColumnCodec.ColumnPredictor(c));
            }
            Assert.Equal(0, TrajectoryColumnCodec.ColumnConstBit(TrajectoryColumnCodec.ColVelZ));
            Assert.Equal(1 << 5, TrajectoryColumnCodec.ColumnConstBit(TrajectoryColumnCodec.ColFlags));
        }

        [Fact]
        public void Layout_TwoPointList_PinsTheBytes()
        {
            var a = new TrajectoryPoint
            {
                ut = D(0x0102030405060708UL), latitude = D(0x10UL), longitude = D(0x20UL), altitude = D(0x30UL),
                rotation = new Quaternion(F(1), F(2), F(3), F(4)), velocity = new Vector3(F(5), F(6), F(7)),
                bodyName = "Mun", funds = D(0x99UL), science = F(0xAA), reputation = F(0xBB),
                recordedGroundClearance = D(0xCCUL), flags = 1
            };
            var b = a;
            b.ut = D(0x0102030405060709UL);
            b.flags = 2;
            byte[] bytes = Encode(new List<TrajectoryPoint> { a, b });

            var expected = new List<byte>();
            expected.AddRange(BitConverter.GetBytes(2));
            expected.Add(0x1F); // body, funds, science, reputation, clearance constant; flags varies
            expected.AddRange(BitConverter.GetBytes(1)); // body index of "Mun"
            expected.AddRange(BitConverter.GetBytes(0x99UL));
            expected.AddRange(BitConverter.GetBytes(0xAAu));
            expected.AddRange(BitConverter.GetBytes(0xBBu));
            expected.AddRange(BitConverter.GetBytes(0xCCUL));
            // ut: first-order delta {x0, 1}, shuffled into 8 planes of 2 bytes.
            expected.AddRange(new byte[] { 0x08, 0x01, 0x07, 0x00, 0x06, 0x00, 0x05, 0x00, 0x04, 0x00, 0x03, 0x00, 0x02, 0x00, 0x01, 0x00 });
            // lat / lon / alt: second-order {x0, 0}.
            expected.AddRange(new byte[] { 0x10, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 });
            expected.AddRange(new byte[] { 0x20, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 });
            expected.AddRange(new byte[] { 0x30, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 });
            for (byte v = 1; v <= 7; v++)
                expected.AddRange(new byte[] { v, 0, 0, 0, 0, 0, 0, 0 });
            expected.AddRange(new byte[] { 1, 2 }); // flags, no predictor
            Assert.Equal(expected.ToArray(), bytes);
        }

        [Fact]
        public void Read_UnknownMaskBits_AreRejected()
        {
            byte[] bytes = Encode(SmoothTrack(3));
            bytes[4] |= 0x40;
            var ex = Assert.Throws<InvalidDataException>(() => Decode(bytes, out _));
            Assert.Contains("const mask", ex.Message);
        }

        [Fact]
        public void Read_NegativeOrImpossibleCount_IsRejected()
        {
            byte[] negative = BitConverter.GetBytes(-1);
            Assert.Throws<InvalidDataException>(() => Decode(negative, out _));

            byte[] bytes = Encode(SmoothTrack(3));
            Array.Copy(BitConverter.GetBytes(50_000_000), 0, bytes, 0, 4);
            var ex = Assert.Throws<InvalidDataException>(() => Decode(bytes, out _));
            Assert.Contains("exceeds remaining-bytes-based bound", ex.Message);
        }

        [Fact]
        public void Read_TruncatedColumn_ThrowsEndOfStream()
        {
            byte[] bytes = Encode(SmoothTrack(40));
            var cut = new byte[bytes.Length - 3];
            Array.Copy(bytes, cut, cut.Length);
            Assert.Throws<EndOfStreamException>(() => Decode(cut, out _));
        }

        [Fact]
        public void Read_BodyIndexOutOfRange_IsRejected()
        {
            var points = SmoothTrack(2);
            byte[] bytes = Encode(points);
            Array.Copy(BitConverter.GetBytes(17), 0, bytes, 5, 4); // the constant body index
            Assert.Throws<InvalidDataException>(() => Decode(bytes, out _));
        }
    }
}
