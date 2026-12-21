using System;
using System.IO;
using System.IO.Compression;

namespace Parsek
{
    /// <summary>
    /// A compressed rewind file could not be read back: its container is damaged (bad header,
    /// inflate error, CRC or length mismatch). Thrown by <see cref="RewindFileContainer"/> so a
    /// caller can tell damage apart from an ordinary I/O error.
    /// </summary>
    internal sealed class RewindFileDamagedException : Exception
    {
        internal string Reason { get; }

        internal RewindFileDamagedException(string reason)
            : base("rewind file damaged: " + reason)
        {
            Reason = reason;
        }
    }

    /// <summary>What one stored rewind file held: its container, stored size and plain size.</summary>
    internal struct RewindFileStats
    {
        internal bool Compressed;
        internal long StoredBytes;
        internal long RawBytes;
    }

    /// <summary>
    /// The compressed container of Parsek's rewind files (design-recorder-format-step.md 8.2):
    /// a standard gzip file (RFC 1952) holding the exact bytes KSP's <c>SaveGame</c> wrote,
    /// stored as <c>&lt;plain path&gt;.gz</c> beside the logical plain name. Written by hand
    /// (fixed 10-byte header, one raw Deflate stream, CRC-32 and length trailer) and read by
    /// hand (the header parsed here, the CRC and length checked here), so no check depends on
    /// the runtime's <c>GZipStream</c>. The reader accepts every header a standard gzip writer
    /// produces (the optional FEXTRA, FNAME, FCOMMENT and FHCRC fields of RFC 1952), because a
    /// stored file may have been unpacked and packed again by an outside tool. Directory-agnostic: every method takes the plain path
    /// or the stored path; the callers own which directory that is. Nothing else in the tree
    /// names the compressed suffix.
    /// </summary>
    internal static class RewindFileContainer
    {
        internal const string CompressedSuffix = ".gz";

        internal const int HeaderLength = 10;
        internal const int TrailerLength = 8;

        internal const string ReasonTruncated = "truncated";
        internal const string ReasonBadMagic = "bad-magic";
        internal const string ReasonUnsupportedFlags = "unsupported-flags";
        internal const string ReasonHeaderCrcMismatch = "header-crc-mismatch";
        internal const string ReasonInflateError = "inflate-error";
        internal const string ReasonCrcMismatch = "crc-mismatch";
        internal const string ReasonLengthMismatch = "length-mismatch";

        /// <summary>The write refusal: a file already stands under the destination's name.</summary>
        internal const string ReasonDestinationExists = "destination-exists";

        /// <summary>
        /// The write failure: the compressed file just written did not read back as the plain
        /// bytes (followed by <c>: </c> and the decode reason or <c>bytes-differ</c>).
        /// </summary>
        internal const string ReasonVerifyFailed = "verify-failed";
        internal const string VerifyReasonBytesDiffer = "bytes-differ";

        /// <summary>
        /// Test seam: called with the path of the compressed file
        /// <see cref="TryWriteCompressedFromPlain"/> just wrote, before it reads the file back,
        /// so a test can damage the stored bytes. Null in every player build.
        /// </summary>
        internal static Action<string> AfterCompressedWriteForTesting;

        private const string Tag = "RewindFile";

        /// <summary>The stored name of a compressed file for <paramref name="plainPath"/>.</summary>
        internal static string CompressedPathFor(string plainPath)
        {
            return plainPath + CompressedSuffix;
        }

        /// <summary>True when <paramref name="storedPath"/> names the compressed container.</summary>
        internal static bool IsCompressedPath(string storedPath)
        {
            return !string.IsNullOrEmpty(storedPath)
                && storedPath.EndsWith(CompressedSuffix, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// The stored file for a logical plain path: the compressed sibling when it exists,
        /// else the plain file when it exists, else null.
        /// </summary>
        internal static string ResolveExisting(string plainPath)
        {
            if (string.IsNullOrEmpty(plainPath))
                return null;
            string compressed = CompressedPathFor(plainPath);
            if (File.Exists(compressed))
                return compressed;
            if (File.Exists(plainPath))
                return plainPath;
            return null;
        }

        /// <summary>
        /// Pure: the logical stem of a stored file name, <c>&lt;stem&gt;&lt;ext&gt;</c> or
        /// <c>&lt;stem&gt;&lt;ext&gt;.gz</c> (<paramref name="plainExtension"/> such as
        /// <c>.sfs</c>, matched case-insensitively); null for any other name or an empty stem.
        /// </summary>
        internal static string StoredNameStem(string fileName, string plainExtension)
        {
            if (string.IsNullOrEmpty(fileName) || string.IsNullOrEmpty(plainExtension))
                return null;
            string compressedExtension = plainExtension + CompressedSuffix;
            string suffix = null;
            if (fileName.EndsWith(compressedExtension, StringComparison.OrdinalIgnoreCase))
                suffix = compressedExtension;
            else if (fileName.EndsWith(plainExtension, StringComparison.OrdinalIgnoreCase))
                suffix = plainExtension;
            if (suffix == null || fileName.Length <= suffix.Length)
                return null;
            return fileName.Substring(0, fileName.Length - suffix.Length);
        }

        /// <summary>
        /// Pure: true for the safe-write temp of a compressed file
        /// (<c>&lt;stem&gt;&lt;ext&gt;.gz.tmp</c>), which only a crash mid-write leaves behind.
        /// </summary>
        internal static bool IsCompressedWriteTempName(string fileName, string plainExtension)
        {
            if (string.IsNullOrEmpty(fileName) || string.IsNullOrEmpty(plainExtension))
                return false;
            return fileName.EndsWith(
                plainExtension + CompressedSuffix + FileIOUtils.SafeWriteTempSuffix,
                StringComparison.OrdinalIgnoreCase);
        }

        // ------------------------------------------------------------------ pure codec

        /// <summary>
        /// Pure: the gzip container of <paramref name="plain"/>: header <c>1f 8b 08 00</c>,
        /// mtime 0, XFL 0, OS 255, one raw Deflate stream (Optimal), CRC-32 and length mod 2^32.
        /// </summary>
        internal static byte[] Encode(byte[] plain)
        {
            byte[] data = plain ?? new byte[0];
            using (var output = new MemoryStream())
            {
                output.Write(new byte[] { 0x1f, 0x8b, 0x08, 0x00, 0, 0, 0, 0, 0x00, 0xff }, 0, HeaderLength);
                using (var deflater = new DeflateStream(output, CompressionLevel.Optimal, leaveOpen: true))
                    deflater.Write(data, 0, data.Length);
                WriteUInt32LittleEndian(output, Crc32.Compute(data));
                WriteUInt32LittleEndian(output, unchecked((uint)data.Length));
                return output.ToArray();
            }
        }

        // RFC 1952 FLG bits. FTEXT is only a hint about the content and changes nothing here;
        // the top three bits are reserved and must be zero.
        private const byte FlagHeaderCrc = 0x02;
        private const byte FlagExtra = 0x04;
        private const byte FlagName = 0x08;
        private const byte FlagComment = 0x10;
        private const byte FlagsReserved = 0xE0;

        /// <summary>
        /// Pure: the offset of the Deflate body after the gzip header of <paramref name="stored"/>
        /// (RFC 1952 2.3.1): the fixed 10 bytes, then, as FLG says, FEXTRA (2-byte length and
        /// that many bytes), FNAME and FCOMMENT (each up to and including a zero byte) and FHCRC
        /// (the low 16 bits of the CRC-32 of every header byte before it, checked). False with
        /// <see cref="ReasonBadMagic"/>, <see cref="ReasonUnsupportedFlags"/> (a reserved FLG
        /// bit set), <see cref="ReasonTruncated"/> (an optional field runs into the trailer) or
        /// <see cref="ReasonHeaderCrcMismatch"/>. The caller has checked the length covers the
        /// fixed header and the trailer.
        /// </summary>
        internal static bool TryParseHeader(byte[] stored, out int bodyOffset, out string reason)
        {
            bodyOffset = 0;
            reason = null;
            if (stored[0] != 0x1f || stored[1] != 0x8b || stored[2] != 0x08)
            {
                reason = ReasonBadMagic;
                return false;
            }
            byte flags = stored[3];
            if ((flags & FlagsReserved) != 0)
            {
                reason = ReasonUnsupportedFlags;
                return false;
            }

            int limit = stored.Length - TrailerLength;
            int offset = HeaderLength;
            if ((flags & FlagExtra) != 0)
            {
                if (offset + 2 > limit)
                {
                    reason = ReasonTruncated;
                    return false;
                }
                int extraLength = stored[offset] | (stored[offset + 1] << 8);
                offset += 2;
                if (extraLength > limit - offset)
                {
                    reason = ReasonTruncated;
                    return false;
                }
                offset += extraLength;
            }
            if ((flags & FlagName) != 0 && !TrySkipZeroTerminated(stored, limit, ref offset))
            {
                reason = ReasonTruncated;
                return false;
            }
            if ((flags & FlagComment) != 0 && !TrySkipZeroTerminated(stored, limit, ref offset))
            {
                reason = ReasonTruncated;
                return false;
            }
            if ((flags & FlagHeaderCrc) != 0)
            {
                if (offset + 2 > limit)
                {
                    reason = ReasonTruncated;
                    return false;
                }
                uint expected = (uint)(stored[offset] | (stored[offset + 1] << 8));
                uint actual = Crc32.Compute(stored, 0, offset) & 0xFFFF;
                if (actual != expected)
                {
                    reason = ReasonHeaderCrcMismatch;
                    return false;
                }
                offset += 2;
            }
            bodyOffset = offset;
            return true;
        }

        private static bool TrySkipZeroTerminated(byte[] stored, int limit, ref int offset)
        {
            for (int i = offset; i < limit; i++)
            {
                if (stored[i] == 0)
                {
                    offset = i + 1;
                    return true;
                }
            }
            return false;
        }

        /// <summary>
        /// Pure: decodes and verifies a stored container fully in memory. False with one of the
        /// <c>Reason*</c> constants when the header is not a gzip Deflate header
        /// (<see cref="TryParseHeader"/>), the Deflate stream does not inflate, or the trailer's
        /// CRC-32 or length disagrees.
        /// </summary>
        internal static bool TryDecode(byte[] stored, out byte[] plain, out string reason)
        {
            plain = null;
            reason = null;
            if (stored == null || stored.Length < HeaderLength + TrailerLength)
            {
                reason = ReasonTruncated;
                return false;
            }
            if (!TryParseHeader(stored, out int bodyOffset, out reason))
                return false;

            int trailer = stored.Length - TrailerLength;
            uint expectedCrc = ReadUInt32LittleEndian(stored, trailer);
            uint expectedLength = ReadUInt32LittleEndian(stored, trailer + 4);

            byte[] inflated;
            bool overLength = false;
            try
            {
                using (var input = new MemoryStream(stored, bodyOffset, trailer - bodyOffset, writable: false))
                using (var inflater = new DeflateStream(input, CompressionMode.Decompress))
                using (var output = new MemoryStream())
                {
                    var buffer = new byte[81920];
                    int read;
                    while ((read = inflater.Read(buffer, 0, buffer.Length)) > 0)
                    {
                        output.Write(buffer, 0, read);
                        if (output.Length > expectedLength)
                        {
                            // The trailer bounds the output: a body that inflates past it is
                            // damaged, and reading on would only spend memory.
                            overLength = true;
                            break;
                        }
                    }
                    inflated = output.ToArray();
                }
            }
            catch (Exception)
            {
                reason = ReasonInflateError;
                return false;
            }

            if (overLength)
            {
                reason = ReasonLengthMismatch;
                return false;
            }
            if (Crc32.Compute(inflated) != expectedCrc)
            {
                reason = ReasonCrcMismatch;
                return false;
            }
            if (unchecked((uint)inflated.Length) != expectedLength)
            {
                reason = ReasonLengthMismatch;
                return false;
            }

            plain = inflated;
            return true;
        }

        /// <summary><see cref="TryDecode"/>, throwing <see cref="RewindFileDamagedException"/>.</summary>
        internal static byte[] Decode(byte[] stored)
        {
            if (!TryDecode(stored, out byte[] plain, out string reason))
                throw new RewindFileDamagedException(reason);
            return plain;
        }

        // ------------------------------------------------------------------ file shell

        /// <summary>
        /// Reads <paramref name="plainSource"/>, gzips it and safe-writes it (temp then rename)
        /// to <paramref name="plainDestination"/> + <c>.gz</c>, then reads the written file back
        /// and decodes it with <see cref="TryDecode"/> (CRC and length checked): true only when
        /// the decoded bytes equal the plain bytes, because the caller deletes the plain source
        /// next. On a decode failure or a difference it logs a Warn, deletes the compressed file
        /// this call wrote (no save can name it yet: the name was free before the write) and
        /// returns false with <see cref="ReasonVerifyFailed"/>, so the caller takes its plain
        /// fallback. Never overwrites: when either stored name of the destination already
        /// exists (<see cref="ResolveExisting"/>), it returns false with
        /// <see cref="ReasonDestinationExists"/> and writes nothing, because that file belongs
        /// to another save that names it. Any other failure returns false with the reason and
        /// leaves the destination as it was; the source is never touched.
        /// </summary>
        internal static bool TryWriteCompressedFromPlain(
            string plainSource, string plainDestination, out RewindFileStats stats, out string failureReason)
        {
            stats = default(RewindFileStats);
            failureReason = null;
            try
            {
                if (ResolveExisting(plainDestination) != null)
                {
                    failureReason = ReasonDestinationExists;
                    return false;
                }
                byte[] plain = File.ReadAllBytes(plainSource);
                byte[] stored = Encode(plain);
                string compressedPath = CompressedPathFor(plainDestination);
                FileIOUtils.SafeWriteBytes(stored, compressedPath, Tag);
                AfterCompressedWriteForTesting?.Invoke(compressedPath);
                string verifyReason = VerifyWrittenCopy(compressedPath, plain);
                if (verifyReason != null)
                {
                    failureReason = ReasonVerifyFailed + ": " + verifyReason;
                    DeleteUnverifiedCopy(compressedPath, failureReason);
                    return false;
                }
                stats.Compressed = true;
                stats.RawBytes = plain.LongLength;
                stats.StoredBytes = stored.LongLength;
                return true;
            }
            catch (Exception ex)
            {
                failureReason = ex.GetType().Name + ": " + ex.Message;
                return false;
            }
        }

        /// <summary>
        /// Null when the file at <paramref name="compressedPath"/> decodes to exactly
        /// <paramref name="plain"/>; else the decode reason or <see cref="VerifyReasonBytesDiffer"/>.
        /// A read error propagates to the caller's catch.
        /// </summary>
        private static string VerifyWrittenCopy(string compressedPath, byte[] plain)
        {
            byte[] readBack = File.ReadAllBytes(compressedPath);
            if (!TryDecode(readBack, out byte[] decoded, out string decodeReason))
                return decodeReason;
            if (!BytesEqual(decoded, plain))
                return VerifyReasonBytesDiffer;
            return null;
        }

        /// <summary>
        /// Deletes the compressed file the same write call just put at
        /// <paramref name="compressedPath"/> after it failed its read-back, logging one Warn.
        /// A failed delete is logged too; the caller's plain fallback still writes the plain
        /// file beside it, so the plain bytes stay on disk.
        /// </summary>
        private static void DeleteUnverifiedCopy(string compressedPath, string failureReason)
        {
            string name = Path.GetFileName(compressedPath);
            try
            {
                File.Delete(compressedPath);
                ParsekLog.Warn(Tag,
                    "Compressed copy failed its read-back (" + failureReason + "); deleted: file=" + name);
            }
            catch (Exception ex)
            {
                ParsekLog.Warn(Tag,
                    "Compressed copy failed its read-back (" + failureReason + "); delete failed (" +
                    ex.GetType().Name + ": " + ex.Message + "): file=" + name);
            }
        }

        private static bool BytesEqual(byte[] a, byte[] b)
        {
            if (a.Length != b.Length)
                return false;
            for (int i = 0; i < a.Length; i++)
            {
                if (a[i] != b[i])
                    return false;
            }
            return true;
        }

        /// <summary>
        /// Puts the plain bytes of <paramref name="storedPath"/> at <paramref name="plainTarget"/>:
        /// a plain stored file is copied; a compressed one is inflated and verified fully in
        /// memory before anything is written. Throws <see cref="RewindFileDamagedException"/>
        /// for a damaged container (no target written) and the ordinary I/O exceptions otherwise.
        /// </summary>
        internal static RewindFileStats ExpandTo(string storedPath, string plainTarget)
        {
            var stats = new RewindFileStats();
            if (!IsCompressedPath(storedPath))
            {
                File.Copy(storedPath, plainTarget, true);
                long length = new FileInfo(plainTarget).Length;
                stats.StoredBytes = length;
                stats.RawBytes = length;
                return stats;
            }

            byte[] stored = File.ReadAllBytes(storedPath);
            byte[] plain = Decode(stored);
            File.WriteAllBytes(plainTarget, plain);
            stats.Compressed = true;
            stats.StoredBytes = stored.LongLength;
            stats.RawBytes = plain.LongLength;
            return stats;
        }

        /// <summary>
        /// The plain bytes of <paramref name="storedPath"/>: a plain file as read, a compressed
        /// one verified as <see cref="ExpandTo"/> does (throws
        /// <see cref="RewindFileDamagedException"/> on damage).
        /// </summary>
        internal static byte[] ReadPlainBytes(string storedPath)
        {
            byte[] bytes = File.ReadAllBytes(storedPath);
            return IsCompressedPath(storedPath) ? Decode(bytes) : bytes;
        }

        private static void WriteUInt32LittleEndian(Stream stream, uint value)
        {
            stream.WriteByte((byte)(value & 0xFF));
            stream.WriteByte((byte)((value >> 8) & 0xFF));
            stream.WriteByte((byte)((value >> 16) & 0xFF));
            stream.WriteByte((byte)((value >> 24) & 0xFF));
        }

        private static uint ReadUInt32LittleEndian(byte[] data, int offset)
        {
            return (uint)data[offset]
                | ((uint)data[offset + 1] << 8)
                | ((uint)data[offset + 2] << 16)
                | ((uint)data[offset + 3] << 24);
        }
    }
}
