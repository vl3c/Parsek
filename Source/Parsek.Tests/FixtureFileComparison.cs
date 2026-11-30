using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;

namespace Parsek.Tests
{
    /// <summary>
    /// Compares a committed fixture file with a fresh build of it by content, not by the
    /// bytes one platform's writer happened to produce. Two differences are not content:
    /// CRLF versus LF line endings (the text sidecars come from the running platform's
    /// writer), and the compressed body of a PSN0 snapshot sidecar (`_vessel.craft`,
    /// `_ghost.craft`), whose deflate output depends on the zlib the runtime links: the
    /// same payload packs to different bytes under classic zlib and zlib-ng (Fedora), so a
    /// raw byte comparison would red a correct fixture on one machine and pass on another.
    /// A snapshot sidecar is therefore compared as its header (magic, format version,
    /// schema generation, codec, payload length, payload CRC32; the compressed length is
    /// the one field that legitimately varies) plus its decompressed payload.
    /// </summary>
    internal static class FixtureFileComparison
    {
        private static readonly byte[] SnapshotMagic = Encoding.ASCII.GetBytes("PSN0");
        private const byte SnapshotCodecDeflate = 1;
        // magic, int format version, int schema generation, byte codec,
        // int payload length, int compressed length, uint payload CRC32.
        private const int SnapshotHeaderBytes = 4 + 4 + 4 + 1 + 4 + 4 + 4;
        private const int CompressedLengthOffset = 4 + 4 + 4 + 1 + 4;

        internal static bool SameContent(byte[] committed, byte[] built)
        {
            return Canonical(committed).SequenceEqual(Canonical(built));
        }

        /// <summary>The bytes the comparison reads: a decodable PSN0 snapshot as header
        /// without its compressed length plus the decompressed payload; anything else
        /// (including a PSN0 file that does not decode) CRLF-normalized.</summary>
        internal static byte[] Canonical(byte[] bytes)
        {
            byte[] snapshot = TryCanonicalSnapshot(bytes);
            return snapshot ?? NormalizeLineEndings(bytes);
        }

        private static byte[] TryCanonicalSnapshot(byte[] bytes)
        {
            if (bytes == null || bytes.Length < SnapshotHeaderBytes)
                return null;
            for (int i = 0; i < SnapshotMagic.Length; i++)
                if (bytes[i] != SnapshotMagic[i])
                    return null;
            if (bytes[4 + 4 + 4] != SnapshotCodecDeflate)
                return null;
            int payloadLength = BitConverter.ToInt32(bytes, 4 + 4 + 4 + 1);
            int compressedLength = BitConverter.ToInt32(bytes, CompressedLengthOffset);
            if (payloadLength < 0 || compressedLength < 0
                || SnapshotHeaderBytes + compressedLength != bytes.Length)
                return null;
            byte[] payload;
            try
            {
                using (var input = new MemoryStream(bytes, SnapshotHeaderBytes, compressedLength))
                using (var inflater = new DeflateStream(input, CompressionMode.Decompress))
                using (var output = new MemoryStream())
                {
                    inflater.CopyTo(output);
                    payload = output.ToArray();
                }
            }
            catch (Exception ex) when (ex is InvalidDataException || ex is IOException)
            {
                // InvalidDataException (a SystemException, not an IOException) on .NET
                // Framework; mono's native zlib wrapper throws a plain IOException
                // ("Corrupted data") instead.
                return null;
            }
            if (payload.Length != payloadLength)
                return null;
            var result = new List<byte>(SnapshotHeaderBytes + payload.Length);
            for (int i = 0; i < CompressedLengthOffset; i++)
                result.Add(bytes[i]);
            for (int i = CompressedLengthOffset + 4; i < SnapshotHeaderBytes; i++)
                result.Add(bytes[i]);
            result.AddRange(payload);
            return result.ToArray();
        }

        internal static byte[] NormalizeLineEndings(byte[] bytes)
        {
            var result = new List<byte>(bytes.Length);
            for (int i = 0; i < bytes.Length; i++)
            {
                if (bytes[i] == (byte)'\r' && i + 1 < bytes.Length && bytes[i + 1] == (byte)'\n') continue;
                result.Add(bytes[i]);
            }
            return result.ToArray();
        }
    }
}
