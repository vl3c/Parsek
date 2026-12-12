using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using Parsek.Analyzer;
using Parsek.Analyzer.Rules;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// design-recorder-format-step.md 8.2 to 8.5 and 10.2: the compressed Rewind-to-Launch
    /// container (<see cref="RewindFileContainer"/>), the launch-save resolver, the write with
    /// its plain fallback, the expand on rewind, the collector, INV9, the Timeline existence
    /// check and the R9 damaged-save message.
    /// </summary>
    [Collection("Sequential")]
    public class RewindSaveContainerTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();
        private readonly List<string> screenMessages = new List<string>();
        private readonly string tempDir;

        private const string SaveText =
            "GAME\n{\n\tversion = 1.12.5\n\tFLIGHTSTATE\n\t{\n\t\tversion = 1.12.5\n\t\tUT = 1000\n\t}\n}\n";

        public RewindSaveContainerTests()
        {
            RecordingStore.SuppressLogging = false;
            RecordingStore.ResetForTesting();
            RewindContext.ResetForTesting();
            ParsekScenario.ResetInstanceForTesting();
            WarpToTimeRequest.ResetForTesting();
            ParsekFileCollector.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.ScreenMessageSinkForTesting = (msg, _) => screenMessages.Add(msg);

            tempDir = Path.Combine(Path.GetTempPath(), "parsek_rwc_" + Guid.NewGuid().ToString("N").Substring(0, 8));
            Directory.CreateDirectory(tempDir);
        }

        public void Dispose()
        {
            RewindFileContainer.AfterCompressedWriteForTesting = null;
            RecordingPaths.SaveRootOverrideForTesting = null;
            ParsekFileCollector.ResetForTesting();
            ParsekScenario.ResetInstanceForTesting();
            WarpToTimeRequest.ResetForTesting();
            RewindContext.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
            RecordingStore.SuppressLogging = true;
            RecordingStore.ResetForTesting();
            try { if (Directory.Exists(tempDir)) Directory.Delete(tempDir, true); }
            catch { }
        }

        private static byte[] SampleBytes(int length, int seed = 7)
        {
            // Save-like text: compressible but not trivially so.
            var sb = new StringBuilder();
            var rng = new Random(seed);
            while (sb.Length < length)
                sb.Append("\t\tkey").Append(rng.Next(0, 50)).Append(" = ").Append(rng.NextDouble().ToString("R",
                    System.Globalization.CultureInfo.InvariantCulture)).Append('\n');
            return Encoding.UTF8.GetBytes(sb.ToString(0, length));
        }

        private string SaveDir()
        {
            string dir = Path.Combine(tempDir, "save");
            Directory.CreateDirectory(Path.Combine(dir, "Parsek", "Saves"));
            RecordingPaths.SaveRootOverrideForTesting = dir;
            return dir;
        }

        private static string StoredPlain(string saveDir, string name)
        {
            return Path.Combine(saveDir, "Parsek", "Saves", name + ".sfs");
        }

        private static string WriteCompressedSave(string saveDir, string name, string text = SaveText)
        {
            string path = StoredPlain(saveDir, name) + ".gz";
            File.WriteAllBytes(path, RewindFileContainer.Encode(Encoding.UTF8.GetBytes(text)));
            return path;
        }

        // ------------------------------------------------------------------ codec

        [Theory]
        [InlineData(0)]
        [InlineData(1)]
        [InlineData(100)]
        [InlineData(200000)]
        public void Encode_Decode_RoundTripsTheExactBytes(int length)
        {
            byte[] plain = SampleBytes(length);

            byte[] stored = RewindFileContainer.Encode(plain);

            Assert.True(RewindFileContainer.TryDecode(stored, out byte[] back, out string reason), reason);
            Assert.Equal(plain, back);
        }

        [Fact]
        public void Encode_WritesTheFixedGzipHeaderAndTrailer()
        {
            byte[] plain = SampleBytes(5000);

            byte[] stored = RewindFileContainer.Encode(plain);

            Assert.Equal(new byte[] { 0x1f, 0x8b, 0x08, 0x00, 0, 0, 0, 0, 0x00, 0xff }, stored.Take(10).ToArray());
            int t = stored.Length - 8;
            uint crc = BitConverter.ToUInt32(stored, t);
            uint len = BitConverter.ToUInt32(stored, t + 4);
            Assert.Equal(Crc32.Compute(plain), crc);
            Assert.Equal((uint)plain.Length, len);
            Assert.True(stored.Length < plain.Length / 2, "expected the save text to compress");
        }

        [Fact]
        public void Encode_BytesDecodeWithAnIndependentGzipReader()
        {
            byte[] plain = SampleBytes(50000);
            byte[] stored = RewindFileContainer.Encode(plain);

            using (var input = new MemoryStream(stored))
            using (var gz = new GZipStream(input, CompressionMode.Decompress))
            using (var output = new MemoryStream())
            {
                gz.CopyTo(output);
                Assert.Equal(plain, output.ToArray());
            }
        }

        [Fact]
        public void Decode_Truncated()
        {
            byte[] stored = RewindFileContainer.Encode(SampleBytes(100));
            AssertDamaged(stored.Take(12).ToArray(), RewindFileContainer.ReasonTruncated);
            AssertDamaged(null, RewindFileContainer.ReasonTruncated);
        }

        [Theory]
        [InlineData(0)]
        [InlineData(1)]
        [InlineData(2)]
        public void Decode_BadMagic(int index)
        {
            byte[] stored = RewindFileContainer.Encode(SampleBytes(100));
            stored[index] ^= 0x40;
            AssertDamaged(stored, RewindFileContainer.ReasonBadMagic);
        }

        [Theory]
        [InlineData(0x20)]
        [InlineData(0x40)]
        [InlineData(0x80)]
        public void Decode_ReservedFlagBit_IsUnsupported(int flag)
        {
            byte[] stored = RewindFileContainer.Encode(SampleBytes(100));
            stored[3] = (byte)flag;
            AssertDamaged(stored, RewindFileContainer.ReasonUnsupportedFlags);
        }

        /// <summary>
        /// Re-wraps <paramref name="encoded"/>'s Deflate body and trailer behind
        /// <paramref name="header"/> (a full gzip header, optional fields included).
        /// </summary>
        private static byte[] WithHeader(byte[] encoded, byte[] header)
        {
            var bytes = new List<byte>(header);
            bytes.AddRange(encoded.Skip(RewindFileContainer.HeaderLength));
            return bytes.ToArray();
        }

        private static byte[] HeaderWithCrc16(List<byte> header)
        {
            uint crc = Crc32.Compute(header.ToArray()) & 0xFFFF;
            header.Add((byte)(crc & 0xFF));
            header.Add((byte)(crc >> 8));
            return header.ToArray();
        }

        [Fact]
        public void Decode_AcceptsTheFnameHeaderPythonGzipWrites()
        {
            // The header of the owner's Eve 2 launch save (EVE2-LAUNCH-SAVE-GZIP-FNAME), which a
            // hand save repair packed again with Python's gzip module: FLG FNAME, mtime, XFL 2
            // (best compression), OS 255, then the zero-terminated original name.
            byte[] plain = SampleBytes(20000);
            var header = new List<byte> { 0x1f, 0x8b, 0x08, 0x08, 0xa8, 0x38, 0x1d, 0x6b, 0x02, 0xff };
            header.AddRange(Encoding.ASCII.GetBytes("parsek_rw_a58d88.sfs"));
            header.Add(0);
            byte[] stored = WithHeader(RewindFileContainer.Encode(plain), header.ToArray());

            Assert.True(RewindFileContainer.TryDecode(stored, out byte[] back, out string reason), reason);
            Assert.Equal(plain, back);
            Assert.Equal(plain, RewindFileContainer.Decode(stored));
        }

        [Theory]
        [InlineData(0x01)] // FTEXT
        [InlineData(0x02)] // FHCRC
        [InlineData(0x04)] // FEXTRA
        [InlineData(0x08)] // FNAME
        [InlineData(0x10)] // FCOMMENT
        [InlineData(0x1f)] // all of them
        public void Decode_AcceptsEveryOptionalHeaderField(int flags)
        {
            byte[] plain = SampleBytes(5000);
            var header = new List<byte> { 0x1f, 0x8b, 0x08, (byte)flags, 0, 0, 0, 0, 0, 0xff };
            if ((flags & 0x04) != 0)
                header.AddRange(new byte[] { 4, 0, (byte)'A', (byte)'P', 0, 0 }); // XLEN 4, one empty subfield
            if ((flags & 0x08) != 0)
                header.AddRange(Encoding.ASCII.GetBytes("parsek_rw_ab.sfs\0"));
            if ((flags & 0x10) != 0)
                header.AddRange(Encoding.ASCII.GetBytes("a comment\0"));
            byte[] fullHeader = (flags & 0x02) != 0 ? HeaderWithCrc16(header) : header.ToArray();
            byte[] stored = WithHeader(RewindFileContainer.Encode(plain), fullHeader);

            Assert.True(RewindFileContainer.TryDecode(stored, out byte[] back, out string reason), reason);
            Assert.Equal(plain, back);

            // The same bytes are a gzip file to an independent reader.
            using (var input = new MemoryStream(stored))
            using (var gz = new GZipStream(input, CompressionMode.Decompress))
            using (var output = new MemoryStream())
            {
                gz.CopyTo(output);
                Assert.Equal(plain, output.ToArray());
            }
        }

        [Fact]
        public void Decode_HeaderCrc_MatchesAnIndependentValue()
        {
            // FLG FHCRC|FEXTRA|FNAME|FCOMMENT; 0x6e85 is the low 16 bits of zlib.crc32 over these
            // 24 header bytes, computed outside Parsek.
            byte[] plain = SampleBytes(300);
            var header = new List<byte> { 0x1f, 0x8b, 0x08, 0x1e, 0, 0, 0, 0, 0, 0xff, 3, 0 };
            header.AddRange(Encoding.ASCII.GetBytes("abcn.sfs\0hi\0"));
            header.Add(0x85);
            header.Add(0x6e);
            byte[] stored = WithHeader(RewindFileContainer.Encode(plain), header.ToArray());

            Assert.True(RewindFileContainer.TryDecode(stored, out byte[] back, out string reason), reason);
            Assert.Equal(plain, back);

            stored[header.Count - 2] ^= 0x01;
            AssertDamaged(stored, RewindFileContainer.ReasonHeaderCrcMismatch);
        }

        [Fact]
        public void Decode_OptionalFieldRunningIntoTheTrailer_IsTruncated()
        {
            byte[] encoded = RewindFileContainer.Encode(SampleBytes(100));

            // FNAME with no zero byte before the trailer.
            var unterminated = new List<byte> { 0x1f, 0x8b, 0x08, 0x08, 0, 0, 0, 0, 0, 0xff };
            unterminated.AddRange(Enumerable.Repeat((byte)'x', 4));
            unterminated.AddRange(new byte[8]);
            AssertDamaged(unterminated.ToArray(), RewindFileContainer.ReasonTruncated);

            // FEXTRA whose XLEN reaches past the body.
            byte[] overlong = WithHeader(encoded,
                new byte[] { 0x1f, 0x8b, 0x08, 0x04, 0, 0, 0, 0, 0, 0xff, 0xff, 0xff });
            AssertDamaged(overlong, RewindFileContainer.ReasonTruncated);

            // FHCRC with no room for its two bytes.
            var noCrc = new List<byte> { 0x1f, 0x8b, 0x08, 0x02, 0, 0, 0, 0, 0, 0xff, 0x00 };
            noCrc.AddRange(new byte[8]);
            AssertDamaged(noCrc.ToArray(), RewindFileContainer.ReasonTruncated);
        }

        [Fact]
        public void Decode_InflateError()
        {
            byte[] stored = RewindFileContainer.Encode(SampleBytes(100));
            // BFINAL=1, BTYPE=11 (reserved): not a valid Deflate block.
            stored[10] = 0x07;
            AssertDamaged(stored, RewindFileContainer.ReasonInflateError);
        }

        [Fact]
        public void Decode_CrcMismatch()
        {
            byte[] stored = RewindFileContainer.Encode(SampleBytes(1000));
            stored[stored.Length - 8] ^= 0x01;
            AssertDamaged(stored, RewindFileContainer.ReasonCrcMismatch);
        }

        [Fact]
        public void Decode_LengthMismatch()
        {
            byte[] stored = RewindFileContainer.Encode(SampleBytes(1000));
            stored[stored.Length - 4] ^= 0x01; // 1000 -> 1001
            AssertDamaged(stored, RewindFileContainer.ReasonLengthMismatch);

            byte[] shorter = RewindFileContainer.Encode(SampleBytes(1000));
            shorter[shorter.Length - 3] = 0; // 1000 (0x03e8) -> 232: inflates past the claim
            AssertDamaged(shorter, RewindFileContainer.ReasonLengthMismatch);
        }

        private static void AssertDamaged(byte[] stored, string expectedReason)
        {
            Assert.False(RewindFileContainer.TryDecode(stored, out byte[] plain, out string reason));
            Assert.Null(plain);
            Assert.Equal(expectedReason, reason);
            var ex = Assert.Throws<RewindFileDamagedException>(() => RewindFileContainer.Decode(stored));
            Assert.Equal(expectedReason, ex.Reason);
        }

        // ------------------------------------------------------------------ resolver

        [Fact]
        public void ResolveExisting_CompressedFirst_ThenPlain_ElseNull()
        {
            string plain = Path.Combine(tempDir, "parsek_rw_aa.sfs");
            Assert.Null(RewindFileContainer.ResolveExisting(plain));
            Assert.Null(RewindFileContainer.ResolveExisting(null));

            File.WriteAllText(plain, "x");
            Assert.Equal(plain, RewindFileContainer.ResolveExisting(plain));

            File.WriteAllText(plain + ".gz", "y");
            Assert.Equal(plain + ".gz", RewindFileContainer.ResolveExisting(plain));

            File.Delete(plain);
            Assert.Equal(plain + ".gz", RewindFileContainer.ResolveExisting(plain));
        }

        [Fact]
        public void ResolveRewindSavePath_FindsTheCompressedSaveUnderParsekSaves()
        {
            string saveDir = SaveDir();
            Assert.Null(RecordingPaths.ResolveRewindSavePath("parsek_rw_cc"));
            Assert.Null(RecordingPaths.ResolveRewindSavePath(null));

            string gz = WriteCompressedSave(saveDir, "parsek_rw_cc");

            Assert.Equal(Path.GetFullPath(gz), RecordingPaths.ResolveRewindSavePath("parsek_rw_cc"));
        }

        [Fact]
        public void StoredNameStem_StripsEitherSuffix()
        {
            Assert.Equal("parsek_rw_a1", RewindFileContainer.StoredNameStem("parsek_rw_a1.sfs", ".sfs"));
            Assert.Equal("parsek_rw_a1", RewindFileContainer.StoredNameStem("parsek_rw_a1.sfs.gz", ".sfs"));
            Assert.Equal("parsek_rw_a1", RewindFileContainer.StoredNameStem("parsek_rw_a1.SFS.GZ", ".sfs"));
            Assert.Null(RewindFileContainer.StoredNameStem("parsek_rw_a1.sfs.gz.tmp", ".sfs"));
            Assert.Null(RewindFileContainer.StoredNameStem(".sfs", ".sfs"));
            Assert.Null(RewindFileContainer.StoredNameStem("x.txt", ".sfs"));
            Assert.True(RewindFileContainer.IsCompressedWriteTempName("parsek_rw_a1.sfs.gz.tmp", ".sfs"));
            Assert.False(RewindFileContainer.IsCompressedWriteTempName("parsek_rw_a1.sfs.tmp", ".sfs"));
        }

        // ------------------------------------------------------------------ file shell

        [Fact]
        public void ExpandTo_PlainIsCopied_CompressedIsInflated()
        {
            byte[] plainBytes = SampleBytes(30000);
            string plainStored = Path.Combine(tempDir, "a.sfs");
            File.WriteAllBytes(plainStored, plainBytes);
            string gzStored = Path.Combine(tempDir, "b.sfs.gz");
            File.WriteAllBytes(gzStored, RewindFileContainer.Encode(plainBytes));

            RewindFileStats copied = RewindFileContainer.ExpandTo(plainStored, Path.Combine(tempDir, "out1.sfs"));
            RewindFileStats inflated = RewindFileContainer.ExpandTo(gzStored, Path.Combine(tempDir, "out2.sfs"));

            Assert.False(copied.Compressed);
            Assert.Equal(plainBytes.Length, copied.RawBytes);
            Assert.True(inflated.Compressed);
            Assert.Equal(plainBytes.Length, inflated.RawBytes);
            Assert.Equal(new FileInfo(gzStored).Length, inflated.StoredBytes);
            Assert.Equal(plainBytes, File.ReadAllBytes(Path.Combine(tempDir, "out1.sfs")));
            Assert.Equal(plainBytes, File.ReadAllBytes(Path.Combine(tempDir, "out2.sfs")));
            Assert.Equal(plainBytes, RewindFileContainer.ReadPlainBytes(gzStored));
            Assert.Equal(plainBytes, RewindFileContainer.ReadPlainBytes(plainStored));
        }

        [Fact]
        public void ExpandTo_DamagedCompressed_ThrowsAndWritesNoTarget()
        {
            byte[] stored = RewindFileContainer.Encode(SampleBytes(3000));
            stored[stored.Length - 7] ^= 0x10;
            string gzStored = Path.Combine(tempDir, "c.sfs.gz");
            File.WriteAllBytes(gzStored, stored);
            string target = Path.Combine(tempDir, "out.sfs");

            var ex = Assert.Throws<RewindFileDamagedException>(() => RewindFileContainer.ExpandTo(gzStored, target));

            Assert.Equal(RewindFileContainer.ReasonCrcMismatch, ex.Reason);
            Assert.False(File.Exists(target));
            Assert.Throws<RewindFileDamagedException>(() => RewindFileContainer.ReadPlainBytes(gzStored));
        }

        [Fact]
        public void StoreRootRewindSave_WritesCompressed_DeletesTheRootCopy()
        {
            string saveDir = SaveDir();
            byte[] plainBytes = Encoding.UTF8.GetBytes(SaveText + new string('#', 4000));
            string root = Path.Combine(saveDir, "parsek_rw_d1.sfs");
            File.WriteAllBytes(root, plainBytes);
            string dest = StoredPlain(saveDir, "parsek_rw_d1");

            FlightRecorder.StoreRootRewindSave(root, dest, "parsek_rw_d1");

            Assert.False(File.Exists(root));
            Assert.False(File.Exists(dest));
            Assert.False(File.Exists(dest + ".gz.tmp"));
            Assert.Equal(plainBytes, RewindFileContainer.ReadPlainBytes(dest + ".gz"));
            Assert.Contains(logLines, l => l.Contains("[INFO][Recorder]")
                && l.Contains("Rewind save written compressed: name=parsek_rw_d1 raw=" + plainBytes.Length + " stored="));
            Assert.DoesNotContain(logLines, l => l.Contains("failed its read-back"));
        }

        // The compressed copy is read back and decoded before the caller deletes the plain
        // root copy; a copy that does not read back as the plain bytes is deleted and the plain
        // file is moved instead.
        [Fact]
        public void StoreRootRewindSave_ReadBackFails_DeletesTheCopyAndKeepsPlain()
        {
            string saveDir = SaveDir();
            byte[] plainBytes = Encoding.UTF8.GetBytes(SaveText + new string('#', 4000));
            string root = Path.Combine(saveDir, "parsek_rw_d3.sfs");
            File.WriteAllBytes(root, plainBytes);
            string dest = StoredPlain(saveDir, "parsek_rw_d3");
            RewindFileContainer.AfterCompressedWriteForTesting = FlipOneBodyByte;

            FlightRecorder.StoreRootRewindSave(root, dest, "parsek_rw_d3");

            Assert.False(File.Exists(root));
            Assert.False(File.Exists(dest + ".gz"));
            Assert.Equal(plainBytes, File.ReadAllBytes(dest));
            Assert.Equal(dest, RewindFileContainer.ResolveExisting(dest));
            Assert.Contains(logLines, l => l.Contains("[WARN][RewindFile]")
                && l.Contains("Compressed copy failed its read-back (verify-failed: ")
                && l.Contains("deleted: file=parsek_rw_d3.sfs.gz"));
            Assert.Contains(logLines, l => l.Contains("[WARN][Recorder]")
                && l.Contains("Rewind save compression failed (verify-failed: ")
                && l.Contains("kept plain: name=parsek_rw_d3"));
            Assert.DoesNotContain(logLines, l => l.Contains("Rewind save written compressed"));
        }

        private static void FlipOneBodyByte(string path)
        {
            byte[] stored = File.ReadAllBytes(path);
            stored[RewindFileContainer.HeaderLength + 2] ^= 0x55;
            File.WriteAllBytes(path, stored);
        }

        [Fact]
        public void StoreRootRewindSave_CompressionFails_KeepsPlain()
        {
            string saveDir = SaveDir();
            byte[] plainBytes = Encoding.UTF8.GetBytes(SaveText);
            string root = Path.Combine(saveDir, "parsek_rw_d2.sfs");
            File.WriteAllBytes(root, plainBytes);
            string dest = StoredPlain(saveDir, "parsek_rw_d2");
            // A directory where the safe-write temp goes forces the compressed write to fail.
            Directory.CreateDirectory(dest + ".gz.tmp");

            FlightRecorder.StoreRootRewindSave(root, dest, "parsek_rw_d2");

            Assert.False(File.Exists(root));
            Assert.False(File.Exists(dest + ".gz"));
            Assert.Equal(plainBytes, File.ReadAllBytes(dest));
            Assert.Equal(dest, RewindFileContainer.ResolveExisting(dest));
            Assert.Contains(logLines, l => l.Contains("[WARN][Recorder]")
                && l.Contains("Rewind save compression failed (") && l.Contains("kept plain: name=parsek_rw_d2"));
            Assert.DoesNotContain(logLines, l => l.Contains("Rewind save written compressed"));
        }

        // A random name that collides with an older launch's save must never replace it or
        // stand beside it (the resolver prefers .gz): the new launch gets no rewind save, as a
        // colliding plain move always gave it.
        [Theory]
        [InlineData(true, false)]
        [InlineData(false, false)]
        [InlineData(true, true)]
        [InlineData(false, true)]
        public void StoreCapturedRewindSave_NameCollision_KeepsTheOlderSave_NamesNothing(
            bool existingCompressed, bool compressionFails)
        {
            string saveDir = SaveDir();
            const string name = "parsek_rw_c1";
            string dest = StoredPlain(saveDir, name);
            byte[] olderBytes = existingCompressed
                ? RewindFileContainer.Encode(Encoding.UTF8.GetBytes(SaveText + "older"))
                : Encoding.UTF8.GetBytes(SaveText + "older");
            string existingPath = existingCompressed ? dest + ".gz" : dest;
            File.WriteAllBytes(existingPath, olderBytes);
            if (compressionFails)
                Directory.CreateDirectory(dest + ".gz.tmp"); // forces the plain fallback
            byte[] newerBytes = Encoding.UTF8.GetBytes(SaveText + "newer launch");
            string root = Path.Combine(saveDir, name + ".sfs");
            File.WriteAllBytes(root, newerBytes);

            bool stored = FlightRecorder.TryStoreCapturedRewindSave(saveDir, root, dest, name);

            Assert.False(stored);
            Assert.Equal(olderBytes, File.ReadAllBytes(existingPath));
            Assert.Equal(existingPath, RewindFileContainer.ResolveExisting(dest));
            Assert.False(File.Exists(existingCompressed ? dest : dest + ".gz"), "a second stored file was written");
            Assert.Equal(newerBytes, File.ReadAllBytes(root));
            Assert.Contains(logLines, l => l.Contains("[WARN][Recorder]")
                && l.Contains("Rewind save name collides with an existing save, not overwritten: name=" + name
                    + " existing=" + Path.GetFileName(existingPath)));
            Assert.Contains(logLines, l => l.Contains("[ERROR][Recorder]")
                && l.Contains("Failed to capture rewind save:"));
            Assert.DoesNotContain(logLines, l => l.Contains("Rewind save written compressed"));
            Assert.DoesNotContain(logLines, l => l.Contains("Rewind save compression failed"));
        }

        [Fact]
        public void StoreCapturedRewindSave_NoCollision_ReturnsTrue()
        {
            string saveDir = SaveDir();
            string root = Path.Combine(saveDir, "parsek_rw_c2.sfs");
            File.WriteAllBytes(root, Encoding.UTF8.GetBytes(SaveText));

            Assert.True(FlightRecorder.TryStoreCapturedRewindSave(
                saveDir, root, StoredPlain(saveDir, "parsek_rw_c2"), "parsek_rw_c2"));
            Assert.DoesNotContain(logLines, l => l.Contains("[ERROR][Recorder]"));
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void TryWriteCompressedFromPlain_DestinationExists_RefusesAndWritesNothing(bool existingCompressed)
        {
            string source = Path.Combine(tempDir, "src.sfs");
            File.WriteAllBytes(source, Encoding.UTF8.GetBytes(SaveText + "new"));
            string dest = Path.Combine(tempDir, "d.sfs");
            byte[] older = Encoding.UTF8.GetBytes("older bytes");
            string existingPath = existingCompressed ? dest + ".gz" : dest;
            File.WriteAllBytes(existingPath, older);

            bool ok = RewindFileContainer.TryWriteCompressedFromPlain(
                source, dest, out RewindFileStats stats, out string reason);

            Assert.False(ok);
            Assert.Equal(RewindFileContainer.ReasonDestinationExists, reason);
            Assert.False(stats.Compressed);
            Assert.Equal(older, File.ReadAllBytes(existingPath));
            if (!existingCompressed)
                Assert.False(File.Exists(dest + ".gz"));
        }

        [Fact]
        public void TryWriteCompressedFromPlain_MissingSource_ReturnsFalseWithAReason()
        {
            string dest = Path.Combine(tempDir, "e.sfs");

            bool ok = RewindFileContainer.TryWriteCompressedFromPlain(
                Path.Combine(tempDir, "absent.sfs"), dest, out RewindFileStats stats, out string reason);

            Assert.False(ok);
            Assert.False(stats.Compressed);
            Assert.False(string.IsNullOrEmpty(reason));
            Assert.False(File.Exists(dest + ".gz"));
        }

        [Theory]
        [InlineData("flip", null)]
        [InlineData("truncate", RewindFileContainer.ReasonTruncated)]
        [InlineData("other-bytes", RewindFileContainer.VerifyReasonBytesDiffer)]
        public void TryWriteCompressedFromPlain_ReadBackFails_DeletesTheCopyAndFails(string damage, string expectedDetail)
        {
            string source = Path.Combine(tempDir, "src.sfs");
            byte[] plain = SampleBytes(6000);
            File.WriteAllBytes(source, plain);
            string dest = Path.Combine(tempDir, "v.sfs");
            RewindFileContainer.AfterCompressedWriteForTesting = path =>
            {
                if (damage == "flip")
                    FlipOneBodyByte(path);
                else if (damage == "truncate")
                    File.WriteAllBytes(path, new byte[] { 0x1f, 0x8b, 0x08 });
                else
                    File.WriteAllBytes(path, RewindFileContainer.Encode(SampleBytes(6000, seed: 11)));
            };

            bool ok = RewindFileContainer.TryWriteCompressedFromPlain(
                source, dest, out RewindFileStats stats, out string reason);

            Assert.False(ok);
            Assert.False(stats.Compressed);
            Assert.StartsWith(RewindFileContainer.ReasonVerifyFailed + ": ", reason);
            if (expectedDetail != null)
                Assert.Equal(RewindFileContainer.ReasonVerifyFailed + ": " + expectedDetail, reason);
            Assert.False(File.Exists(dest + ".gz"));
            Assert.False(File.Exists(dest));
            Assert.Equal(plain, File.ReadAllBytes(source));
            Assert.Contains(logLines, l => l.Contains("[WARN][RewindFile]")
                && l.Contains("Compressed copy failed its read-back (" + reason + "); deleted: file=v.sfs.gz"));
        }

        [Fact]
        public void TryWriteCompressedFromPlain_NormalWrite_ReadsBackAndKeepsTheCopy()
        {
            string source = Path.Combine(tempDir, "src.sfs");
            byte[] plain = SampleBytes(6000);
            File.WriteAllBytes(source, plain);
            string dest = Path.Combine(tempDir, "n.sfs");
            int hookCalls = 0;
            RewindFileContainer.AfterCompressedWriteForTesting = _ => hookCalls++;

            bool ok = RewindFileContainer.TryWriteCompressedFromPlain(
                source, dest, out RewindFileStats stats, out string reason);

            Assert.True(ok);
            Assert.Null(reason);
            Assert.Equal(1, hookCalls);
            Assert.True(stats.Compressed);
            Assert.Equal(plain, RewindFileContainer.ReadPlainBytes(dest + ".gz"));
            Assert.DoesNotContain(logLines, l => l.Contains("failed its read-back"));
        }

        // ------------------------------------------------------------------ readers

        [Fact]
        public void CanRewind_PassesForACompressedSave()
        {
            string saveDir = SaveDir();
            var rec = new Recording { RecordingId = "own", VesselName = "Owner", RewindSaveFileName = "parsek_rw_e1" };

            Assert.False(RewindLauncher.CanRewind(rec, out string missingReason, isRecording: false));
            Assert.Equal("Rewind save file missing", missingReason);

            WriteCompressedSave(saveDir, "parsek_rw_e1");

            Assert.True(RewindLauncher.CanRewind(rec, out string reason, isRecording: false), reason);
        }

        [Fact]
        public void TimelineExistenceCheck_FindsACompressedSave()
        {
            string saveDir = SaveDir();
            Assert.False(TimelineWindowUI.DoesRewindSaveExistUncached("parsek_rw_e2"));

            WriteCompressedSave(saveDir, "parsek_rw_e2");

            Assert.True(TimelineWindowUI.DoesRewindSaveExistUncached("parsek_rw_e2"));
        }

        [Fact]
        public void Rewind_FromACompressedSave_ExpandsItBeforeTheLoad()
        {
            string saveDir = SaveDir();
            WriteCompressedSave(saveDir, "parsek_rw_f1");
            var rec = new Recording { RecordingId = "own", VesselName = "Owner", RewindSaveFileName = "parsek_rw_f1" };

            // Headless the load itself fails after the expand (no KSP game to load into).
            RewindLauncher.InitiateRewind(rec);

            Assert.Contains(logLines, l => l.Contains("[INFO][Rewind]")
                && l.Contains("Rewind save expanded: name=parsek_rw_f1 stored=")
                && l.Contains("raw=" + Encoding.UTF8.GetByteCount(SaveText) + " crc=ok"));
            Assert.DoesNotContain(logLines, l => l.Contains("Rewind save damaged"));
            Assert.Empty(screenMessages);
            Assert.False(File.Exists(Path.Combine(saveDir, "parsek_rw_f1.sfs")), "root temp left behind");
        }

        [Fact]
        public void DamagedSave_PostsOneMessage_AndKeepsTheFile()
        {
            string saveDir = SaveDir();
            string gz = WriteCompressedSave(saveDir, "parsek_rw_f2");
            byte[] bytes = File.ReadAllBytes(gz);
            bytes[bytes.Length - 8] ^= 0x01; // flipped CRC byte
            File.WriteAllBytes(gz, bytes);
            var rec = new Recording { RecordingId = "own", VesselName = "Owner", RewindSaveFileName = "parsek_rw_f2" };

            bool loaded = RewindLauncher.InitiateRewind(rec, out bool damagedSaveAnnounced);

            Assert.False(loaded);
            Assert.True(damagedSaveAnnounced);
            Assert.False(RewatchSession.ShouldPostRewindRefusedMessage(damagedSaveAnnounced));
            Assert.False(RewindContext.IsRewinding);
            string message = Assert.Single(screenMessages);
            Assert.Equal(RewindLauncher.RewindSaveDamagedMessage, message);
            Assert.Equal("Cannot rewind: the saved game for this launch is damaged", message);
            Assert.Contains(logLines, l => l.Contains("[ERROR][Rewind]")
                && l.Contains("Rewind save damaged: name=parsek_rw_f2 reason=crc-mismatch"));
            Assert.DoesNotContain(logLines, l => l.Contains("Rewind save expanded"));
            Assert.False(File.Exists(Path.Combine(saveDir, "parsek_rw_f2.sfs")), "root temp left behind");
            Assert.Equal(bytes, File.ReadAllBytes(gz));
        }

        [Fact]
        public void PlainSaveMissing_KeepsTheLogOnlyFailure_NoMessage()
        {
            SaveDir();
            var rec = new Recording { RecordingId = "own", VesselName = "Owner", RewindSaveFileName = "parsek_rw_f3" };

            Assert.False(RewindLauncher.InitiateRewind(rec, out bool damagedSaveAnnounced));

            Assert.False(damagedSaveAnnounced);
            Assert.True(RewatchSession.ShouldPostRewindRefusedMessage(damagedSaveAnnounced));
            Assert.Empty(screenMessages);
            Assert.Contains(logLines, l => l.Contains("[ERROR][Rewind]") && l.Contains("Rewind failed:"));
        }

        // ------------------------------------------------------------------ collector

        private static string WriteFile(string dir, string relative, string content = "x")
        {
            string path = Path.Combine(dir, relative.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(path, content);
            return path;
        }

        [Fact]
        public void Collector_KeepsReferencedCompressedSaves_DeletesTheOrphanAndTheWriteTemp()
        {
            string dir = Path.Combine(tempDir, "collect");
            Directory.CreateDirectory(dir);
            ParsekFileCollector.SaveDirectoryOverrideForTesting = dir;
            WriteFile(dir, "persistent.sfs",
                "GAME\n{\n\tversion = 1.12.5\n\tSCENARIO\n\t{\n\t\tname = ParsekScenario\n\t\tscene = 5, 7, 8\n"
                + "\t\tRECORDING\n\t\t{\n\t\t\trecordingId = rec-a\n\t\t\trewindSave = parsek_rw_aaa\n\t\t}\n"
                + "\t\tRECORDING\n\t\t{\n\t\t\trecordingId = rec-p\n\t\t\trewindSave = parsek_rw_ppp\n\t\t}\n"
                + "\n\t}\n}\n");
            string keptGz = WriteFile(dir, "Parsek/Saves/parsek_rw_aaa.sfs.gz");
            string keptPlain = WriteFile(dir, "Parsek/Saves/parsek_rw_ppp.sfs");
            string orphanGz = WriteFile(dir, "Parsek/Saves/parsek_rw_bbb.sfs.gz");
            string orphanPlain = WriteFile(dir, "Parsek/Saves/parsek_rw_ccc.sfs");
            string writeTemp = WriteFile(dir, "Parsek/Saves/parsek_rw_aaa.sfs.gz.tmp");
            string careerStart = WriteFile(dir, "Parsek/Saves/parsek_career_start.sfs");

            var result = ParsekFileCollector.Run("test", null);

            Assert.True(result.Ran);
            Assert.True(File.Exists(keptGz), "expected kept: " + keptGz);
            Assert.True(File.Exists(keptPlain), "expected kept: " + keptPlain);
            Assert.False(File.Exists(orphanGz), "expected collected: " + orphanGz);
            Assert.False(File.Exists(orphanPlain), "expected collected: " + orphanPlain);
            Assert.False(File.Exists(writeTemp), "expected collected: " + writeTemp);
            Assert.True(File.Exists(careerStart), "expected kept: " + careerStart);
            Assert.Equal(2, result.RewindSavesDeleted);
            Assert.Equal(1, result.TransientDeleted);
        }

        [Fact]
        public void CollectableRewindSaveNames_BothSuffixes()
        {
            Assert.True(ParsekFileCollector.IsCollectableRewindSaveName("parsek_rw_abc123.sfs"));
            Assert.True(ParsekFileCollector.IsCollectableRewindSaveName("parsek_rw_abc123.sfs.gz"));
            Assert.Equal("parsek_rw_abc123", ParsekFileCollector.RewindSaveStem("parsek_rw_abc123.sfs.gz"));
            Assert.Equal("parsek_rw_abc123", ParsekFileCollector.RewindSaveStem("parsek_rw_abc123.sfs"));
            Assert.False(ParsekFileCollector.IsCollectableRewindSaveName("parsek_rw_.sfs.gz"));
            Assert.False(ParsekFileCollector.IsCollectableRewindSaveName("parsek_rw_abc.sfs.gz.tmp"));
            Assert.False(ParsekFileCollector.IsCollectableRewindSaveName("parsek_career_start.sfs.gz"));
            Assert.True(ParsekFileCollector.IsTransientRewindSaveName("parsek_rw_abc.sfs.gz.tmp"));
            Assert.False(ParsekFileCollector.IsTransientRewindSaveName("parsek_rw_abc.sfs.gz"));
            Assert.False(ParsekFileCollector.IsTransientRewindSaveName("other.sfs.gz.tmp"));
        }

        // ------------------------------------------------------------------ INV9

        private static List<Finding> RunInv9(string saveDir, string rewindId)
        {
            var model = new AnalyzerModel
            {
                SaveName = "inv9",
                SaveDirectory = saveDir,
                Recordings = new List<Recording>
                {
                    new Recording { RecordingId = "rec0", RewindSaveFileName = rewindId },
                },
            };
            return new Inv9RewindPoint().Evaluate(model).ToList();
        }

        [Fact]
        public void Inv9_CompressedSave_ParsesClean_DamagedOneFails()
        {
            string saveDir = Path.Combine(tempDir, "inv9");
            Directory.CreateDirectory(Path.Combine(saveDir, "Parsek", "Saves"));
            WriteCompressedSave(saveDir, "parsek_rw_g1");

            Assert.Empty(RunInv9(saveDir, "parsek_rw_g1"));

            string gz = StoredPlain(saveDir, "parsek_rw_g1") + ".gz";
            byte[] bytes = File.ReadAllBytes(gz);
            bytes[bytes.Length - 8] ^= 0x01;
            File.WriteAllBytes(gz, bytes);

            Finding fail = Assert.Single(RunInv9(saveDir, "parsek_rw_g1"));
            Assert.Equal(VerdictLevel.Fail, fail.Level);
            Assert.Contains("unparsable-rewind-save", fail.Message);
            Assert.Contains("damaged=crc-mismatch", fail.Message);
        }

        [Fact]
        public void Inv9_OrphanInventory_CountsCompressedSavesOncePerId()
        {
            string saveDir = Path.Combine(tempDir, "inv9orphan");
            Directory.CreateDirectory(Path.Combine(saveDir, "Parsek", "Saves"));
            WriteCompressedSave(saveDir, "parsek_rw_kept");
            WriteCompressedSave(saveDir, "parsek_rw_stray");
            File.WriteAllText(StoredPlain(saveDir, "parsek_rw_stray"), SaveText);
            WriteCompressedSave(saveDir, "parsek_rw_stray2");

            List<Finding> findings = RunInv9(saveDir, "parsek_rw_kept");

            Finding info = Assert.Single(findings, f => f.Level == VerdictLevel.Info);
            Assert.Contains("count=2", info.Message);
            Assert.Empty(findings.Where(f => f.Level != VerdictLevel.Info));
        }
    }
}
