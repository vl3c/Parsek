using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// <see cref="FixtureFileComparison"/>: a snapshot sidecar whose payload is the same
    /// but whose deflate bytes differ (another zlib, another level) compares equal; a
    /// changed payload, a changed header field or a changed text file does not.
    /// </summary>
    [Collection("Sequential")]
    public class FixtureFileComparisonTests : IDisposable
    {
        private const int HeaderBytes = 4 + 4 + 4 + 1 + 4 + 4 + 4;
        private readonly string tempDir;

        public FixtureFileComparisonTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
            RecordingStore.SuppressLogging = true;
            RecordingStore.ResetForTesting();
            tempDir = Path.Combine(Path.GetTempPath(), "parsek-fixture-compare-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
            RecordingStore.SuppressLogging = true;
            RecordingStore.ResetForTesting();
            try { Directory.Delete(tempDir, recursive: true); } catch { }
        }

        private byte[] WriteSnapshot(string name, string vesselName)
        {
            var node = new ConfigNode("VESSEL");
            node.AddValue("name", vesselName);
            for (int i = 0; i < 40; i++)
            {
                var part = node.AddNode("PART");
                part.AddValue("name", "probeCoreOcto");
                part.AddValue("persistentId", (100000 + i * 1111).ToString());
            }
            string path = Path.Combine(tempDir, name);
            SnapshotSidecarCodec.Write(path, node);
            return File.ReadAllBytes(path);
        }

        /// <summary>The same file with its payload re-packed as one stored (uncompressed)
        /// deflate block: a valid deflate stream of the same payload in different bytes, the
        /// way a different zlib's output differs. Built by hand because the runtime's own
        /// DeflateStream may ignore the requested level.</summary>
        private static byte[] RepackStored(byte[] snapshot)
        {
            int compressedLength = BitConverter.ToInt32(snapshot, HeaderBytes - 8);
            byte[] payload;
            using (var input = new MemoryStream(snapshot, HeaderBytes, compressedLength))
            using (var inflater = new DeflateStream(input, CompressionMode.Decompress))
            using (var output = new MemoryStream())
            {
                inflater.CopyTo(output);
                payload = output.ToArray();
            }
            Assert.True(payload.Length < 65535, "one stored block holds at most 65535 bytes");
            var packed = new byte[5 + payload.Length];
            packed[0] = 0x01; // BFINAL = 1, BTYPE = 00 (stored)
            packed[1] = (byte)(payload.Length & 0xFF);
            packed[2] = (byte)(payload.Length >> 8);
            packed[3] = (byte)(~payload.Length & 0xFF);
            packed[4] = (byte)((~payload.Length >> 8) & 0xFF);
            Buffer.BlockCopy(payload, 0, packed, 5, payload.Length);
            var result = new byte[HeaderBytes + packed.Length];
            Buffer.BlockCopy(snapshot, 0, result, 0, HeaderBytes);
            BitConverter.GetBytes(packed.Length).CopyTo(result, HeaderBytes - 8);
            Buffer.BlockCopy(packed, 0, result, HeaderBytes, packed.Length);
            return result;
        }

        [Fact]
        public void Snapshot_SamePayloadDifferentDeflateBytes_IsSameContent()
        {
            byte[] written = WriteSnapshot("a_vessel.craft", "Census Probe");
            byte[] repacked = RepackStored(written);
            Assert.False(written.SequenceEqual(repacked), "the repack must change the raw bytes");
            Assert.True(FixtureFileComparison.SameContent(written, repacked));
        }

        [Fact]
        public void Snapshot_DifferentPayload_IsNotSameContent()
        {
            byte[] a = WriteSnapshot("a_vessel.craft", "Census Probe");
            byte[] b = WriteSnapshot("b_vessel.craft", "Census Probf");
            Assert.False(FixtureFileComparison.SameContent(a, b));
        }

        [Fact]
        public void Snapshot_ChangedHeaderField_IsNotSameContent()
        {
            byte[] a = WriteSnapshot("a_vessel.craft", "Census Probe");
            byte[] b = (byte[])a.Clone();
            b[4 + 4] ^= 0x01; // schema generation
            Assert.False(FixtureFileComparison.SameContent(a, b));
            byte[] c = (byte[])a.Clone();
            c[HeaderBytes - 1] ^= 0x01; // payload CRC32
            Assert.False(FixtureFileComparison.SameContent(a, c));
        }

        [Fact]
        public void Snapshot_CorruptBody_IsNotSameContent()
        {
            byte[] a = WriteSnapshot("a_vessel.craft", "Census Probe");
            byte[] b = (byte[])a.Clone();
            int compressedLength = BitConverter.ToInt32(a, HeaderBytes - 8);
            b[HeaderBytes + compressedLength / 2] ^= 0xFF;
            Assert.False(FixtureFileComparison.SameContent(a, b));
            Assert.True(FixtureFileComparison.SameContent(b, (byte[])b.Clone()));
        }

        [Fact]
        public void Text_LineEndingsIgnored_ContentNot()
        {
            byte[] lf = Encoding.UTF8.GetBytes("a = 1\nb = 2\n");
            byte[] crlf = Encoding.UTF8.GetBytes("a = 1\r\nb = 2\r\n");
            byte[] other = Encoding.UTF8.GetBytes("a = 1\nb = 3\n");
            Assert.True(FixtureFileComparison.SameContent(lf, crlf));
            Assert.False(FixtureFileComparison.SameContent(lf, other));
        }
    }
}
