using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using Parsek.Tests.Generators;
using Xunit;

namespace Parsek.Tests
{
    [Collection("Sequential")]
    public class SnapshotSidecarCodecTests : IDisposable
    {
        private const byte CodecDeflate = 1;
        private const string WrapperNodeName = "SNAPSHOT_SIDECAR";
        private const string FallbackNodeName = "SNAPSHOT";
        private readonly string tempDir;

        public SnapshotSidecarCodecTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
            RecordingStore.SuppressLogging = true;
            RecordingStore.ResetForTesting();

            tempDir = Path.Combine(
                Path.GetTempPath(),
                "parsek-snapshot-sidecar-tests-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
            RecordingStore.SuppressLogging = true;
            RecordingStore.ResetForTesting();

            if (Directory.Exists(tempDir))
            {
                try
                {
                    Directory.Delete(tempDir, recursive: true);
                }
                catch
                {
                }
            }
        }

        [Fact]
        public void Write_Load_UnnamedNodeFallsBackToSnapshotNodeName()
        {
            var original = new ConfigNode(string.Empty);
            original.AddValue("name", "Unnamed Snapshot");
            var part = original.AddNode("PART");
            part.AddValue("name", "probeCoreOcto");
            part.AddValue("persistentId", "42");

            string path = Path.Combine(tempDir, "fallback-node-name.craft");
            SnapshotSidecarCodec.Write(path, original);

            ConfigNode loaded;
            SnapshotSidecarProbe probe;
            Assert.True(SnapshotSidecarCodec.TryLoad(path, out loaded, out probe));
            Assert.NotNull(loaded);
            Assert.Equal(SnapshotSidecarEncoding.DeflateV1, probe.Encoding);
            Assert.Equal(FallbackNodeName, probe.NodeName);
            Assert.Equal(FallbackNodeName, loaded.name);

            var expected = original.CreateCopy();
            expected.name = FallbackNodeName;
            AssertConfigNodeEquivalent(expected, loaded);
        }

        [Fact]
        public void Encode_IsWhatWritePutsOnTheDisk()
        {
            ConfigNode node = VesselSnapshotBuilder.CrewedShip("Encoded", "Jebediah Kerman", 7).Build();
            string path = Path.Combine(tempDir, "encoded.craft");
            SnapshotSidecarCodec.Write(path, node);
            Assert.Equal(File.ReadAllBytes(path), SnapshotSidecarCodec.Encode(node));
            Assert.Throws<ArgumentNullException>(() => SnapshotSidecarCodec.Encode(null));
        }

        [Fact]
        public void TryProbe_UnsupportedCodec_ReportsUnknownBinaryMetadata()
        {
            ConfigNode payloadNode = VesselSnapshotBuilder.ProbeShip("Unsupported Codec", pid: 2001).Build();
            string path = Path.Combine(tempDir, "unsupported-codec.craft");
            WriteBinarySnapshotEnvelope(
                path,
                SerializeWrappedPayload(payloadNode),
                SnapshotSidecarCodec.CurrentVersion,
                codec: 7);

            SnapshotSidecarProbe probe;
            Assert.True(SnapshotSidecarCodec.TryProbe(path, out probe));
            Assert.True(probe.Success);
            Assert.False(probe.Supported);
            Assert.Equal(SnapshotSidecarEncoding.UnknownBinary, probe.Encoding);
            Assert.Equal(7, probe.Codec);
            Assert.Equal(SnapshotSidecarCodec.CurrentVersion, probe.FormatVersion);
            Assert.Equal("unsupported snapshot codec 7", probe.FailureReason);
        }

        [Fact]
        public void TryLoad_ChecksumMismatch_ReturnsFalseAfterSuccessfulHeaderProbe()
        {
            ConfigNode original = VesselSnapshotBuilder.FleaRocket(
                "Checksum Mismatch",
                "Jebediah Kerman",
                pid: 3001).Build();
            string path = Path.Combine(tempDir, "checksum-mismatch.craft");
            SnapshotSidecarCodec.Write(path, original);

            byte[] bytes = File.ReadAllBytes(path);
            int checksumOffset = 4 + sizeof(int) + sizeof(int) + sizeof(byte) + sizeof(int) + sizeof(int);
            bytes[checksumOffset] ^= 0x5A;
            File.WriteAllBytes(path, bytes);

            ConfigNode loaded;
            SnapshotSidecarProbe probe;
            Assert.False(SnapshotSidecarCodec.TryLoad(path, out loaded, out probe));
            Assert.Null(loaded);
            Assert.True(probe.Success);
            Assert.Equal("checksum mismatch", probe.FailureReason);
        }

        [Fact]
        public void TryLoad_InvalidWrapperShape_ReturnsWrappedSnapshotParseFailed()
        {
            var wrapper = new ConfigNode(WrapperNodeName);
            wrapper.AddValue("unexpected", "value");
            var inner = wrapper.AddNode("VESSEL");
            inner.AddValue("name", "Bad Wrapper");
            inner.AddValue("persistentId", "4001");

            string path = Path.Combine(tempDir, "invalid-wrapper-shape.craft");
            WriteBinarySnapshotEnvelope(
                path,
                Encoding.UTF8.GetBytes(wrapper.ToString()),
                SnapshotSidecarCodec.CurrentVersion,
                CodecDeflate);

            ConfigNode loaded;
            SnapshotSidecarProbe probe;
            Assert.False(SnapshotSidecarCodec.TryLoad(path, out loaded, out probe));
            Assert.Null(loaded);
            Assert.True(probe.Success);
            Assert.Equal("wrapped snapshot parse failed", probe.FailureReason);
        }

        // ------------------------------------------------------------------ what a file unpacks to

        private const int DeclaredBytes = 1024;
        private const int BombBytes = 64 * 1024 * 1024;
        private const int HeaderBytes = 25;

        [Fact]
        public void TryLoad_BombBehindASmallDeclaredLength_IsRefusedAfterReadingAFractionOfIt()
        {
            byte[] bomb = CompressZeros(BombBytes);
            string path = Path.Combine(tempDir, "bomb.craft");
            WriteEnvelope(path, bomb, DeclaredBytes, 0);
            AssertRefused(path, "uncompressed length mismatch");

            // The inflater pulls its input as it goes, so the input it consumed says how far it
            // ran: the whole 64 MiB needs every compressed byte, one byte past 1 KiB one buffer.
            var input = new CountingStream(bomb);
            Assert.False(SnapshotSidecarCodec.TryInflate(input, DeclaredBytes, out byte[] inflated));
            Assert.Null(inflated);
            Assert.True(bomb.Length > 60 * 1024, "bomb is " + bomb.Length + " bytes");
            Assert.True(input.BytesRead <= 16 * 1024, "consumed " + input.BytesRead + " of " + bomb.Length);
        }

        [Theory]
        [InlineData(-1)]
        [InlineData(1)]
        public void TryLoad_DeclaredLengthOffByOne_IsRefused(int offBy)
        {
            byte[] payload = SerializeWrappedPayload(VesselSnapshotBuilder.ProbeShip("Liar", pid: 5001).Build());
            string path = Path.Combine(tempDir, "liar.craft");
            WriteEnvelope(path, Compress(payload), payload.Length + offBy, ComputeCrc32(payload));
            AssertRefused(path, "uncompressed length mismatch");
        }

        [Fact]
        public void TryLoad_TruncatedFile_IsRefused()
        {
            byte[] payload = SerializeWrappedPayload(VesselSnapshotBuilder.ProbeShip("Cut", pid: 5002).Build());
            byte[] compressed = Compress(payload);
            string path = Path.Combine(tempDir, "cut.craft");

            WriteEnvelope(path, compressed, payload.Length, ComputeCrc32(payload));
            byte[] file = File.ReadAllBytes(path);
            Array.Resize(ref file, file.Length - 10);
            File.WriteAllBytes(path, file);
            AssertRefused(path, "compressed payload truncated");

            // The header agrees with the shortened file, so only the inflater can tell.
            Array.Resize(ref compressed, compressed.Length / 2);
            WriteEnvelope(path, compressed, payload.Length, ComputeCrc32(payload));
            Assert.False(SnapshotSidecarCodec.TryLoad(path, out ConfigNode loaded, out SnapshotSidecarProbe probe));
            Assert.Null(loaded);
            Assert.False(string.IsNullOrEmpty(probe.FailureReason));
        }

        // A stream may hand over less than it is asked for. A single read per payload would take the
        // first short one for the whole snapshot.
        [Theory]
        [InlineData(1)]
        [InlineData(7)]
        public void TryInflate_StreamOfShortReads_StillReadsEveryByte(int mostPerRead)
        {
            byte[] payload = SerializeWrappedPayload(VesselSnapshotBuilder.ProbeShip("Slow", pid: 5003).Build());
            byte[] compressed = Compress(payload);

            Assert.True(SnapshotSidecarCodec.TryInflate(
                new ShortReadStream(compressed, mostPerRead), payload.Length, out byte[] inflated));
            Assert.Equal(payload, inflated);

            Assert.False(SnapshotSidecarCodec.TryInflate(
                new ShortReadStream(compressed, mostPerRead), payload.Length - 1, out inflated));
            Assert.Null(inflated);
            Assert.False(SnapshotSidecarCodec.TryInflate(
                new ShortReadStream(compressed, mostPerRead), payload.Length + 1, out inflated));
            Assert.Null(inflated);
        }

        [Fact]
        public void TryVerifyPayload_LargestPayloadTheWriterAllows_StillReads()
        {
            var payload = new byte[SnapshotSidecarCodec.MaxPayloadBytes];
            for (int i = 0; i < payload.Length; i++)
                payload[i] = (byte)(i >> 10);
            string path = Path.Combine(tempDir, "largest.craft");
            WriteEnvelope(path, Compress(payload), payload.Length, ComputeCrc32(payload));
            Assert.True(SnapshotSidecarCodec.TryVerifyPayload(path, out SnapshotSidecarProbe probe), probe.FailureReason);
        }

        [Fact]
        public void EveryCommittedSnapshot_InflatesToTheBytesAnUnboundedReadGives()
        {
            int checkedFiles = 0;
            foreach (string saveDir in FixtureCorpus.SaveDirs())
            {
                string recordings = Path.Combine(saveDir, "Parsek", "Recordings");
                if (!Directory.Exists(recordings))
                    continue;
                foreach (string path in Directory.GetFiles(recordings, "*.craft"))
                {
                    if (!SnapshotSidecarCodec.TryProbe(path, out SnapshotSidecarProbe probe) || !probe.Supported)
                        continue;
                    byte[] file = File.ReadAllBytes(path);
                    byte[] expected;
                    using (var output = new MemoryStream())
                    {
                        using (var inflater = new DeflateStream(
                                   new MemoryStream(file, HeaderBytes, file.Length - HeaderBytes),
                                   CompressionMode.Decompress))
                            inflater.CopyTo(output);
                        expected = output.ToArray();
                    }

                    Assert.True(SnapshotSidecarCodec.TryInflate(
                        new MemoryStream(file, HeaderBytes, file.Length - HeaderBytes),
                        probe.UncompressedLength, out byte[] actual), path);
                    Assert.True(expected.SequenceEqual(actual), path);
                    Assert.True(SnapshotSidecarCodec.TryVerifyPayload(path, out probe), path + ": " + probe.FailureReason);
                    checkedFiles++;
                }
            }
            Assert.True(checkedFiles > 1000, "checked " + checkedFiles);
        }

        private static void AssertRefused(string path, string reason)
        {
            Assert.False(SnapshotSidecarCodec.TryLoad(path, out ConfigNode loaded, out SnapshotSidecarProbe probe));
            Assert.Null(loaded);
            Assert.Equal(reason, probe.FailureReason);
            Assert.False(SnapshotSidecarCodec.TryVerifyPayload(path, out probe));
            Assert.Equal(reason, probe.FailureReason);
        }

        private static byte[] CompressZeros(int count)
        {
            using (var stream = new MemoryStream())
            {
                using (var deflater = new DeflateStream(stream, CompressionLevel.Optimal, leaveOpen: true))
                {
                    var block = new byte[1024 * 1024];
                    for (int left = count; left > 0; left -= block.Length)
                        deflater.Write(block, 0, Math.Min(left, block.Length));
                }

                return stream.ToArray();
            }
        }

        private static void WriteEnvelope(string path, byte[] compressed, int declaredLength, uint crc)
        {
            using (var stream = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None))
            using (var writer = new BinaryWriter(stream, Encoding.UTF8))
            {
                writer.Write(Encoding.ASCII.GetBytes("PSN0"));
                writer.Write(SnapshotSidecarCodec.CurrentVersion);
                writer.Write(RecordingStore.CurrentRecordingSchemaGeneration);
                writer.Write(CodecDeflate);
                writer.Write(declaredLength);
                writer.Write(compressed.Length);
                writer.Write(crc);
                writer.Write(compressed);
            }
        }

        private sealed class CountingStream : MemoryStream
        {
            internal long BytesRead;

            internal CountingStream(byte[] bytes) : base(bytes, false)
            {
            }

            public override int Read(byte[] buffer, int offset, int count)
            {
                int read = base.Read(buffer, offset, count);
                BytesRead += read;
                return read;
            }
        }

        private sealed class ShortReadStream : MemoryStream
        {
            private readonly int mostPerRead;

            internal ShortReadStream(byte[] bytes, int mostPerRead) : base(bytes, false)
            {
                this.mostPerRead = mostPerRead;
            }

            public override int Read(byte[] buffer, int offset, int count)
            {
                return base.Read(buffer, offset, Math.Min(count, mostPerRead));
            }
        }

        private static byte[] SerializeWrappedPayload(ConfigNode node)
        {
            var wrapper = new ConfigNode(WrapperNodeName);
            string nodeName = string.IsNullOrEmpty(node?.name) ? FallbackNodeName : node.name;
            wrapper.AddNode(nodeName, node.CreateCopy());
            return Encoding.UTF8.GetBytes(wrapper.ToString());
        }

        private static void WriteBinarySnapshotEnvelope(string path, byte[] payload, int version, byte codec)
        {
            byte[] compressedPayload = Compress(payload);
            using (var stream = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None))
            using (var writer = new BinaryWriter(stream, Encoding.UTF8))
            {
                writer.Write(Encoding.ASCII.GetBytes("PSN0"));
                writer.Write(version);
                writer.Write(RecordingStore.CurrentRecordingSchemaGeneration);
                writer.Write(codec);
                writer.Write(payload.Length);
                writer.Write(compressedPayload.Length);
                writer.Write(ComputeCrc32(payload));
                writer.Write(compressedPayload);
            }
        }

        private static byte[] Compress(byte[] payload)
        {
            using (var stream = new MemoryStream())
            {
                using (var deflater = new DeflateStream(stream, CompressionLevel.Optimal, leaveOpen: true))
                {
                    deflater.Write(payload, 0, payload.Length);
                }

                return stream.ToArray();
            }
        }

        private static uint ComputeCrc32(byte[] payload)
        {
            uint crc = 0xFFFFFFFFu;
            for (int i = 0; i < payload.Length; i++)
            {
                crc = (crc >> 8) ^ Crc32Table[(crc ^ payload[i]) & 0xFF];
            }

            return ~crc;
        }

        private static void AssertConfigNodeEquivalent(ConfigNode expected, ConfigNode actual)
        {
            Assert.NotNull(expected);
            Assert.NotNull(actual);

            actual = NormalizeLoadedNode(expected.name, actual);
            Assert.Equal(expected.name, actual.name);
            Assert.Equal(expected.values.Count, actual.values.Count);
            for (int i = 0; i < expected.values.Count; i++)
            {
                Assert.Equal(expected.values[i].name, actual.values[i].name);
                Assert.Equal(expected.values[i].value, actual.values[i].value);
            }

            Assert.Equal(expected.nodes.Count, actual.nodes.Count);
            for (int i = 0; i < expected.nodes.Count; i++)
                AssertConfigNodeEquivalent(expected.nodes[i], actual.nodes[i]);
        }

        private static ConfigNode NormalizeLoadedNode(string expectedName, ConfigNode node)
        {
            if (node == null)
                return null;

            if (node.name == expectedName)
                return node;

            if (node.name == "root" &&
                node.nodes != null &&
                node.nodes.Count == 1 &&
                node.nodes[0].name == expectedName)
            {
                return node.nodes[0];
            }

            return node;
        }

        private static readonly uint[] Crc32Table = BuildCrc32Table();

        private static uint[] BuildCrc32Table()
        {
            var table = new uint[256];
            for (uint i = 0; i < table.Length; i++)
            {
                uint value = i;
                for (int bit = 0; bit < 8; bit++)
                {
                    if ((value & 1u) != 0)
                        value = 0xEDB88320u ^ (value >> 1);
                    else
                        value >>= 1;
                }

                table[i] = value;
            }

            return table;
        }
    }
}
