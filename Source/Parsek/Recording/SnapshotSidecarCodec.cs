using System;
using System.IO;
using System.IO.Compression;
using System.Text;

namespace Parsek
{
    internal enum SnapshotSidecarEncoding
    {
        None = 0,
        DeflateV1 = 1,
        UnknownBinary = 2
    }

    internal struct SnapshotSidecarProbe
    {
        public bool Success;
        public bool Supported;
        public SnapshotSidecarEncoding Encoding;
        public int FormatVersion;
        public int SchemaGeneration;
        public byte Codec;
        public string MagicTag;
        public string NodeName;
        public int UncompressedLength;
        public int CompressedLength;
        public uint Checksum;
        public string FailureReason;
    }

    internal static class SnapshotSidecarCodec
    {
        private static readonly byte[] Magic = Encoding.ASCII.GetBytes("PSN0");
        internal const int CurrentFormatVersion = 0;
        private const byte CodecDeflate = 1;
        private const string WrapperNodeName = "SNAPSHOT_SIDECAR";
        private const string FallbackNodeName = "SNAPSHOT";
        private const int HeaderByteCount = 4 + sizeof(int) + sizeof(int) + sizeof(byte) + sizeof(int) + sizeof(int) + sizeof(uint);
        private const int MaxPayloadBytesLimit = 16 * 1024 * 1024;
        internal const int MaxUntrustedDepth = 64;
        internal const int MaxUntrustedNodes = 200000;
        internal const int MaxUntrustedLines = 500000;
        internal const int MaxUntrustedLineBytes = 1024 * 1024;
        internal const int MaxUntrustedValuesPerNode = 2000;
        internal const int MaxUntrustedReshapedLines = 100;

        internal static int CurrentVersion => CurrentFormatVersion;
        internal static string CurrentEncodingLabel => "DeflateV1";
        internal static string CurrentCompressionLevelLabel => "Optimal";
        internal static CompressionLevel CurrentCompressionLevel => CompressionLevel.Optimal;
        internal static int MaxPayloadBytes => MaxPayloadBytesLimit;

        internal static bool HasBinaryMagic(string path)
        {
            return HasMagic(path, Magic);
        }

        private static bool HasMagic(string path, byte[] magic)
        {
            if (string.IsNullOrEmpty(path) || !File.Exists(path))
                return false;

            using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                if (stream.Length < magic.Length)
                    return false;

                for (int i = 0; i < magic.Length; i++)
                {
                    if (stream.ReadByte() != magic[i])
                        return false;
                }
            }

            return true;
        }

        internal static bool TryProbe(string path, out SnapshotSidecarProbe probe)
        {
            probe = default(SnapshotSidecarProbe);

            if (string.IsNullOrEmpty(path) || !File.Exists(path))
            {
                probe.FailureReason = "file missing";
                return false;
            }

            bool hasBinaryMagic;
            try
            {
                hasBinaryMagic = HasBinaryMagic(path);
            }
            catch (Exception ex)
            {
                probe.FailureReason = ex.GetType().Name + ": " + ex.Message;
                return false;
            }

            if (hasBinaryMagic)
            {
                try
                {
                    return TryProbeBinary(path, out probe);
                }
                catch (Exception ex)
                {
                    probe.FailureReason = ex.GetType().Name + ": " + ex.Message;
                    return false;
                }
            }

            // Not a current-format snapshot sidecar (text, an older binary layout, or
            // garbage): rejected as unsupported with the one reason magic-mismatch.
            probe = new SnapshotSidecarProbe
            {
                Success = true,
                Supported = false,
                Encoding = SnapshotSidecarEncoding.UnknownBinary,
                FormatVersion = -1,
                SchemaGeneration = 0,
                Codec = 0,
                MagicTag = null,
                FailureReason = "magic-mismatch"
            };
            return true;
        }

        internal static bool TryLoad(string path, out ConfigNode node, out SnapshotSidecarProbe probe)
        {
            node = null;
            return TryReadVerifiedPayload(path, out byte[] payload, out probe)
                && TryParse(Encoding.UTF8.GetString(payload), out node, ref probe);
        }

        /// <summary>
        /// Reads and checks a file another player wrote, and leaves its text to
        /// <see cref="TryParseUntrusted"/> and, for its nodes, to <see cref="AddPiece"/>. The text is
        /// measured before any of it is parsed, because stock's <see cref="ConfigNode"/> parser cannot be: it recurses once per
        /// nested node, so a small file nested deep enough overflows the stack, which ends the game
        /// and which no catch sees, it keeps some 400 bytes per node, however short its text, and it
        /// takes minutes over a few hundred kilobytes in a shape the writer never produces.
        /// </summary>
        internal static bool TryReadUntrusted(string path, out byte[] text, out SnapshotSidecarProbe probe)
        {
            return TryReadVerifiedPayload(path, out text, out probe) && IsSafe(text, ref probe);
        }

        /// <summary>The same of a file whose bytes were read already.</summary>
        internal static bool TryReadUntrusted(byte[] file, out byte[] text, out SnapshotSidecarProbe probe)
        {
            return TryReadPayload(() => new MemoryStream(file, false), out text, out probe) && IsSafe(text, ref probe);
        }

        private static bool IsSafe(byte[] text, ref SnapshotSidecarProbe probe)
        {
            probe.FailureReason = DescribeUnsafeText(text);
            return probe.FailureReason == null;
        }

        /// <summary>The craft of the first piece of <see cref="SnapshotPieces.Cut"/>.</summary>
        internal static bool TryParseUntrusted(string firstPiece, out ConfigNode node, ref SnapshotSidecarProbe probe)
        {
            return TryParse(firstPiece, out node, ref probe);
        }

        /// <summary>
        /// Parses a later piece and puts its nodes behind those the craft has: copies, as the craft is,
        /// because stock's copy turns a tab in a value into a space.
        /// </summary>
        internal static void AddPiece(ConfigNode craft, string piece)
        {
            foreach (ConfigNode node in ConfigNode.Parse(piece).nodes)
                craft.nodes.Add(node.CreateCopy());
        }

        /// <summary>
        /// Null when <paramref name="text"/> is safe to hand to the stock parser, else which limit it
        /// passes. The parser skips a brace behind a comment sign, and finds that sign through characters
        /// it ignores, so no brace may follow a slash on its line: which braces count would be a guess.
        /// Two of the parser's costs grow with the square of the
        /// text (decompiled ConfigNode, KSP 1.12.5): PreFormatConfig shifts its whole line list for every
        /// brace that shares a line and for every blank or comment line, and ValueList.Add copies the
        /// node's values for every tenth one. The writer puts every brace on a line of its own and
        /// leaves no line blank but the last.
        /// </summary>
        internal static string DescribeUnsafeText(byte[] text)
        {
            var values = new int[MaxUntrustedDepth + 1];
            int depth = 0;
            int nodes = 0;
            int lines = 0;
            int reshaped = 0;
            int lineStart = 0;
            int braces = 0;
            bool slashOnLine = false;
            bool shown = false;
            bool other = false;
            for (int i = 0; i <= text.Length; i++)
            {
                byte c = i < text.Length ? text[i] : (byte)'\n';
                switch (c)
                {
                    case (byte)'{':
                        if (slashOnLine)
                            return "a brace after a slash";
                        braces++;
                        nodes++;
                        if (++depth > MaxUntrustedDepth)
                            return "nested deeper than " + MaxUntrustedDepth;
                        values[depth] = 0;
                        break;
                    case (byte)'}':
                        if (slashOnLine)
                            return "a brace after a slash";
                        braces++;
                        if (depth > 0)
                            depth--;
                        break;
                    case (byte)'\n':
                    case (byte)'\r':
                        lines++;
                        if (braces > 1 || braces == 1 && other)
                            reshaped += braces;
                        else if (braces == 0 && !shown)
                            reshaped++;
                        if (reshaped > MaxUntrustedReshapedLines)
                            return "more than " + MaxUntrustedReshapedLines + " blank lines or shared brace lines";
                        if (i - lineStart > MaxUntrustedLineBytes)
                            return "a line over " + MaxUntrustedLineBytes + " bytes";
                        lineStart = i + 1;
                        braces = 0;
                        slashOnLine = shown = other = false;
                        break;
                    case (byte)' ':
                    case (byte)'\t':
                        break;
                    default:
                        other = true;
                        if (c == (byte)'/')
                            slashOnLine = true;
                        else if (c > (byte)' ' && c < 0x7F && !slashOnLine)
                            shown = true;
                        if (c == (byte)'=' && ++values[depth] > MaxUntrustedValuesPerNode)
                            return "more than " + MaxUntrustedValuesPerNode + " values in a node";
                        break;
                }
            }
            if (nodes > MaxUntrustedNodes)
                return "more than " + MaxUntrustedNodes + " nodes";
            return lines > MaxUntrustedLines ? "more than " + MaxUntrustedLines + " lines" : null;
        }

        private static bool TryParse(string serialized, out ConfigNode node, ref SnapshotSidecarProbe probe)
        {
            node = null;
            try
            {
                node = DeserializeWrappedPayload(serialized, out string nodeName);
                if (node == null)
                {
                    probe.FailureReason = "wrapped snapshot parse failed";
                    return false;
                }

                probe.NodeName = nodeName;
                return true;
            }
            catch (Exception ex)
            {
                probe.FailureReason = ex.GetType().Name + ": " + ex.Message;
                return false;
            }
        }

        /// <summary>
        /// The save gate's payload check: probes the header, then reads, decompresses and checks
        /// the payload's length and CRC32, without the ConfigNode parse <see cref="TryLoad"/> runs.
        /// True when the payload is the bytes the codec wrote; the probe carries the failure reason
        /// otherwise (the same reasons <see cref="TryLoad"/> reports for those steps).
        /// </summary>
        internal static bool TryVerifyPayload(string path, out SnapshotSidecarProbe probe)
        {
            return TryReadVerifiedPayload(path, out _, out probe);
        }

        /// <summary>The file's text, checked against the header but not parsed.</summary>
        internal static bool TryReadVerifiedPayload(
            string path, out byte[] payload, out SnapshotSidecarProbe probe)
        {
            payload = null;
            if (!TryProbe(path, out probe))
                return false;

            if (!probe.Supported)
                return false;

            return TryReadPayload(
                () => new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read), out payload, out probe);
        }

        private static bool TryReadPayload(Func<Stream> open, out byte[] payload, out SnapshotSidecarProbe probe)
        {
            payload = null;
            probe = default(SnapshotSidecarProbe);
            try
            {
                using (Stream stream = open())
                using (var reader = new BinaryReader(stream, Encoding.UTF8))
                {
                    if (!TryReadBinaryHeader(reader, stream, out probe) || !probe.Supported)
                        return false;

                    byte[] compressedPayload = reader.ReadBytes(probe.CompressedLength);
                    if (compressedPayload.Length != probe.CompressedLength)
                    {
                        probe.FailureReason = "compressed payload truncated";
                        return false;
                    }

                    if (!TryInflate(
                            new MemoryStream(compressedPayload, false),
                            probe.UncompressedLength,
                            out byte[] decompressed))
                    {
                        probe.FailureReason = "uncompressed length mismatch";
                        return false;
                    }

                    if (Crc32.Compute(decompressed) != probe.Checksum)
                    {
                        probe.FailureReason = "checksum mismatch";
                        return false;
                    }

                    payload = decompressed;
                    return true;
                }
            }
            catch (InvalidDataException)
            {
                probe.FailureReason = "compressed payload invalid";
                return false;
            }
            catch (Exception ex)
            {
                probe.FailureReason = ex.GetType().Name + ": " + ex.Message;
                return false;
            }
        }

        internal static void Write(string path, ConfigNode node)
        {
            FileIOUtils.SafeWriteBytes(Encode(node), path, "RecordingStore");
        }

        /// <summary>The whole file for <paramref name="node"/>, as <see cref="Write"/> puts it on the disk.</summary>
        internal static byte[] Encode(ConfigNode node) => EncodePayload(SerializeWrappedPayload(node));

        /// <summary>Writes a payload <see cref="SerializeWrappedPayload"/> built. The file's bytes
        /// depend on the payload alone.</summary>
        internal static void WritePayload(string path, byte[] payload)
            => FileIOUtils.SafeWriteBytes(EncodePayload(payload), path, "RecordingStore");

        // The whole file for a payload SerializeWrappedPayload built.
        private static byte[] EncodePayload(byte[] payload)
        {
            if (payload == null)
                throw new ArgumentNullException(nameof(payload));
            if (payload.Length > MaxPayloadBytesLimit)
                throw new InvalidOperationException($"Snapshot sidecar payload too large ({payload.Length} bytes)");

            byte[] compressedPayload = Compress(payload);
            if (compressedPayload.Length > MaxPayloadBytesLimit)
                throw new InvalidOperationException($"Compressed snapshot sidecar payload too large ({compressedPayload.Length} bytes)");

            return AssembleFile(payload, compressedPayload);
        }

        /// <summary>
        /// The whole file for a payload (the text <see cref="TryReadVerifiedPayload"/> gives) and its
        /// Deflate stream, whoever compressed it. The caller keeps both under <see cref="MaxPayloadBytes"/>.
        /// </summary>
        internal static byte[] AssembleFile(byte[] payload, byte[] compressedPayload)
        {
            using (var stream = new MemoryStream())
            using (var writer = new BinaryWriter(stream, Encoding.UTF8))
            {
                writer.Write(Magic);
                writer.Write(CurrentFormatVersion);
                writer.Write(RecordingStore.CurrentRecordingSchemaGeneration);
                writer.Write(CodecDeflate);
                writer.Write(payload.Length);
                writer.Write(compressedPayload.Length);
                writer.Write(Crc32.Compute(payload));
                writer.Write(compressedPayload);
                writer.Flush();
                return stream.ToArray();
            }
        }

        internal static string GetEncodingLabel(SnapshotSidecarProbe probe)
        {
            if (probe.Encoding == SnapshotSidecarEncoding.DeflateV1)
                return CurrentEncodingLabel;
            return "UnknownBinary";
        }

        internal static string DescribeProbe(SnapshotSidecarProbe probe)
        {
            return string.Format(
                System.Globalization.CultureInfo.InvariantCulture,
                "success={0} supported={1} encoding={2} version={3} generation={4} codec={5} magic={6} node={7} " +
                "uncompressedBytes={8} compressedBytes={9} checksum={10} failure={11}",
                probe.Success,
                probe.Supported,
                GetEncodingLabel(probe),
                probe.FormatVersion,
                probe.SchemaGeneration,
                probe.Codec,
                probe.MagicTag ?? "<none>",
                string.IsNullOrEmpty(probe.NodeName) ? "<none>" : probe.NodeName,
                probe.UncompressedLength,
                probe.CompressedLength,
                probe.Checksum,
                string.IsNullOrEmpty(probe.FailureReason) ? "<none>" : "'" + probe.FailureReason + "'");
        }

        private static bool TryProbeBinary(string path, out SnapshotSidecarProbe probe)
        {
            probe = default(SnapshotSidecarProbe);

            using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            using (var reader = new BinaryReader(stream, Encoding.UTF8))
            {
                return TryReadBinaryHeader(reader, stream, out probe);
            }
        }

        private static bool TryReadBinaryHeader(BinaryReader reader, Stream stream, out SnapshotSidecarProbe probe)
        {
            probe = new SnapshotSidecarProbe
            {
                Encoding = SnapshotSidecarEncoding.UnknownBinary
            };

            if (stream.Length < HeaderByteCount)
            {
                probe.FailureReason = "binary header truncated";
                return false;
            }

            for (int i = 0; i < Magic.Length; i++)
            {
                if (reader.ReadByte() != Magic[i])
                {
                    probe.FailureReason = "binary magic mismatch";
                    return false;
                }
            }

            int formatVersion = reader.ReadInt32();
            int schemaGeneration = reader.ReadInt32();
            byte codec = reader.ReadByte();
            int uncompressedLength = reader.ReadInt32();
            int compressedLength = reader.ReadInt32();
            uint checksum = reader.ReadUInt32();

            if (uncompressedLength < 0)
            {
                probe.FailureReason = "negative uncompressed length";
                return false;
            }

            if (uncompressedLength > MaxPayloadBytesLimit)
            {
                probe.FailureReason = $"uncompressed payload too large ({uncompressedLength} bytes)";
                return false;
            }

            if (compressedLength < 0)
            {
                probe.FailureReason = "negative compressed length";
                return false;
            }

            if (compressedLength > MaxPayloadBytesLimit)
            {
                probe.FailureReason = $"compressed payload too large ({compressedLength} bytes)";
                return false;
            }

            long remainingBytes = stream.Length - stream.Position;
            if (remainingBytes != compressedLength)
            {
                probe.FailureReason = remainingBytes < compressedLength
                    ? "compressed payload truncated"
                    : "compressed length mismatch";
                return false;
            }

            bool supported = BuildGateReason(formatVersion, schemaGeneration) == null
                && codec == CodecDeflate;
            probe = new SnapshotSidecarProbe
            {
                Success = true,
                Supported = supported,
                Encoding = supported ? SnapshotSidecarEncoding.DeflateV1 : SnapshotSidecarEncoding.UnknownBinary,
                FormatVersion = formatVersion,
                SchemaGeneration = schemaGeneration,
                Codec = codec,
                MagicTag = Encoding.ASCII.GetString(Magic),
                NodeName = null,
                UncompressedLength = uncompressedLength,
                CompressedLength = compressedLength,
                Checksum = checksum,
                FailureReason = supported
                    ? null
                    : BuildUnsupportedReason(formatVersion, schemaGeneration, codec)
            };
            return true;
        }

        // The SaveFormat gate for the header stamps: Current, or Upgradable with a registered step
        // (a PSN0 layout step is a decode branch here, registered with a null node delegate).
        internal static string BuildGateReason(int formatVersion, int schemaGeneration)
        {
            string reason = SaveFormat.GateReason(
                SaveFormat.RecordingSchemaGeneration, schemaGeneration, zeroIsMissing: true,
                "generation-missing", "generation-older", "generation-newer", out _);
            if (reason != null)
                return reason;
            if (SaveFormat.GateReason(SaveFormat.Snapshot, formatVersion, zeroIsMissing: false,
                    "format", "format", "format", out _) != null)
                return $"format-version-mismatch version {formatVersion}";
            return null;
        }

        private static string BuildUnsupportedReason(int formatVersion, int schemaGeneration, byte codec)
        {
            string gate = BuildGateReason(formatVersion, schemaGeneration);
            if (gate != null)
                return gate;
            if (codec != CodecDeflate)
                return $"unsupported snapshot codec {codec}";
            return "unsupported snapshot sidecar";
        }

        /// <summary>The snapshot's text inside its wrapper node, as UTF-8.</summary>
        internal static byte[] SerializeWrappedPayload(ConfigNode node)
        {
            if (node == null)
                throw new ArgumentNullException(nameof(node));
            string nodeName = string.IsNullOrEmpty(node.name) ? FallbackNodeName : node.name;
            return Encoding.UTF8.GetBytes(ConfigNodeText.WriteWrapped(WrapperNodeName, nodeName, node));
        }

        private static ConfigNode DeserializeWrappedPayload(string serialized, out string nodeName)
        {
            nodeName = null;
            bool quick = SnapshotQuickRead.TryRead(serialized, out ConfigNode parsed);
            if (!quick)
                parsed = ConfigNode.Parse(serialized);
            if (parsed == null)
                return null;

            ConfigNode wrapper = parsed.GetNode(WrapperNodeName);
            if (wrapper == null || wrapper.values == null || wrapper.nodes == null)
                return null;

            if (wrapper.values.Count != 0 || wrapper.nodes.Count != 1 || wrapper.nodes[0] == null)
                return null;

            nodeName = wrapper.nodes[0].name;
            // The quick reader gives back only trees a copy would not change, and nothing else
            // holds this one.
            return quick ? wrapper.nodes[0] : wrapper.nodes[0].CreateCopy();
        }

        private static byte[] Compress(byte[] payload)
        {
            using (var stream = new MemoryStream())
            {
                using (var deflater = new DeflateStream(stream, CurrentCompressionLevel, leaveOpen: true))
                {
                    deflater.Write(payload, 0, payload.Length);
                }

                return stream.ToArray();
            }
        }

        /// <summary>
        /// Inflates <paramref name="compressed"/> into exactly <paramref name="declaredLength"/>
        /// bytes; false when the stream holds fewer or more. A shared file comes from another
        /// player, so the header's length (capped by <see cref="MaxPayloadBytesLimit"/>) bounds
        /// what is held: one byte past it proves the header wrong and nothing further is inflated.
        /// </summary>
        internal static bool TryInflate(Stream compressed, int declaredLength, out byte[] inflated)
        {
            inflated = null;
            using (var inflater = new DeflateStream(compressed, CompressionMode.Decompress))
            {
                var buffer = new byte[declaredLength];
                int filled = 0;
                while (filled < declaredLength)
                {
                    int read = inflater.Read(buffer, filled, declaredLength - filled);
                    if (read <= 0)
                        return false;
                    filled += read;
                }

                if (inflater.ReadByte() >= 0)
                    return false;

                inflated = buffer;
                return true;
            }
        }
    }
}
