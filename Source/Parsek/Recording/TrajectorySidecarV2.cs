using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text;

namespace Parsek
{
    /// <summary>
    /// PSK0 format 2: the compressed column layout of the trajectory sidecar
    /// (docs/dev/design-recorder-format-step.md section 5). A recording is written in it only
    /// when its own <see cref="Recording.RecordingFormatVersion"/> is 2, through the dispatch in
    /// <see cref="TrajectorySidecarBinary.Write"/>; a file is read through it when its header
    /// says 2, through the dispatch in <see cref="TrajectorySidecarBinary.Read"/>.
    ///
    /// <para>File: the v1 header prefix (magic, format version, schema generation, sidecar
    /// epoch, recording id), then headerFlags (bit 0 section-authoritative, bit 1 flat list
    /// from the body-fixed primary rebuild, bits 2-7 zero), codec (1 = raw Deflate), int32
    /// uncompressed length (0 &lt; n &lt;= 32 MiB), int32 compressed length (exactly the bytes
    /// left), uint32 CRC-32 over the header flags byte followed by the uncompressed body, then
    /// one Deflate stream. The body is the
    /// v1 body in v1 order with every point list in <see cref="TrajectoryColumnCodec"/>'s
    /// encoding; every other row keeps its v1 bytes.</para>
    ///
    /// <para>Lossless contract: the writer starts from the v1 writer's own choices (the
    /// section-authoritative decision, the flat fallback list, the orbit list) and elides a
    /// list only when the reader rebuilds it bit for bit, so a v2 file reads back as the v1
    /// file of the same recording reads. The rebuilds are frozen copies (see the
    /// FROZEN-REBUILDS region) so a later change elsewhere cannot change what an existing file
    /// decodes to.</para>
    /// </summary>
    internal static class TrajectorySidecarV2
    {
        internal const int FormatVersion = 2;
        internal const byte HeaderFlagSectionAuthoritative = 1 << 0;
        internal const byte HeaderFlagFlatFromBodyFixedPrimary = 1 << 1;
        internal const byte HeaderFlagsKnownBits = HeaderFlagSectionAuthoritative | HeaderFlagFlatFromBodyFixedPrimary;
        internal const byte CodecDeflate = 1;
        // The largest measured real body is 274,604 bytes (well under 1 MiB), so 32 MiB leaves
        // a margin of about 120 times while bounding what a crafted few-hundred-KB file can
        // make the reader inflate and then allocate as points.
        internal const int MaxBodyBytes = 32 * 1024 * 1024;

        internal const string ReasonHeaderFlagsUnknown = "header-flags-unknown";
        internal const string ReasonCodecUnsupported = "codec-unsupported";
        internal const string ReasonLengthMismatch = "length-mismatch";
        internal const string ReasonBodyTooLarge = "body-too-large";
        internal const string ReasonInflateFailed = "inflate-failed";
        internal const string ReasonInflatedLengthMismatch = "inflated-length-mismatch";
        internal const string ReasonCrcMismatch = "crc-mismatch";
        internal const string ReasonTruncatedBody = "truncated-body";
        internal const string ReasonTrailingBytes = "trailing-bytes";
        internal const string ReasonHeaderFlagsInvalid = "header-flags-invalid";

        private const int InflateChunkBytes = 64 * 1024;

        internal const string FlatRuleStored = "stored";
        internal const string FlatRuleSectionAuthoritative = "section-authoritative";
        internal const string FlatRuleBodyFixedPrimary = "body-fixed-primary";

        internal struct V2Header
        {
            public byte Flags;
            public byte Codec;
            public int UncompressedLength;
            public int CompressedLength;
            public uint Crc;
            public int BodyOffset;
        }

        internal sealed class WritePlan
        {
            public bool SectionAuthoritative;
            public bool FlatFromBodyFixedPrimary;
            public List<TrajectoryPoint> FlatPoints;
            public List<OrbitSegment> FlatOrbitSegments;

            public byte HeaderFlags =>
                (byte)((SectionAuthoritative ? HeaderFlagSectionAuthoritative : 0)
                    | (FlatFromBodyFixedPrimary ? HeaderFlagFlatFromBodyFixedPrimary : 0));
        }

        internal static string DescribeFlatRule(byte headerFlags)
        {
            if ((headerFlags & HeaderFlagSectionAuthoritative) != 0)
                return FlatRuleSectionAuthoritative;
            if ((headerFlags & HeaderFlagFlatFromBodyFixedPrimary) != 0)
                return FlatRuleBodyFixedPrimary;
            return FlatRuleStored;
        }

        // ------------------------------------------------------------------ equality

        /// <summary>Bitwise point equality: every numeric field by bit pattern, the body by
        /// ordinal string equality, the flags byte equal. NaN equals the same NaN, +0 and -0
        /// differ.</summary>
        internal static bool PointBitsEqual(TrajectoryPoint a, TrajectoryPoint b)
        {
            return TrajectoryColumnCodec.DoubleToBits(a.ut) == TrajectoryColumnCodec.DoubleToBits(b.ut)
                && TrajectoryColumnCodec.DoubleToBits(a.latitude) == TrajectoryColumnCodec.DoubleToBits(b.latitude)
                && TrajectoryColumnCodec.DoubleToBits(a.longitude) == TrajectoryColumnCodec.DoubleToBits(b.longitude)
                && TrajectoryColumnCodec.DoubleToBits(a.altitude) == TrajectoryColumnCodec.DoubleToBits(b.altitude)
                && FloatBitsEqual(a.rotation.x, b.rotation.x)
                && FloatBitsEqual(a.rotation.y, b.rotation.y)
                && FloatBitsEqual(a.rotation.z, b.rotation.z)
                && FloatBitsEqual(a.rotation.w, b.rotation.w)
                && FloatBitsEqual(a.velocity.x, b.velocity.x)
                && FloatBitsEqual(a.velocity.y, b.velocity.y)
                && FloatBitsEqual(a.velocity.z, b.velocity.z)
                && string.Equals(a.bodyName, b.bodyName, StringComparison.Ordinal)
                && TrajectoryColumnCodec.DoubleToBits(a.funds) == TrajectoryColumnCodec.DoubleToBits(b.funds)
                && FloatBitsEqual(a.science, b.science)
                && FloatBitsEqual(a.reputation, b.reputation)
                && TrajectoryColumnCodec.DoubleToBits(a.recordedGroundClearance)
                    == TrajectoryColumnCodec.DoubleToBits(b.recordedGroundClearance)
                && a.flags == b.flags;
        }

        private static bool FloatBitsEqual(float a, float b)
        {
            return TrajectoryColumnCodec.SingleToBits(a) == TrajectoryColumnCodec.SingleToBits(b);
        }

        /// <summary>True when <paramref name="flatPoints"/> is exactly what the reader's rule B
        /// rebuild produces from <paramref name="tracks"/>: the rebuild succeeds (a Relative
        /// section, a non-empty result) and every point is bitwise equal.</summary>
        internal static bool FlatListMatchesBodyFixedPrimaryRebuild(
            List<TrackSection> tracks, List<TrajectoryPoint> flatPoints)
        {
            if (flatPoints == null || flatPoints.Count == 0)
                return false;
            if (!FrozenFlatRebuilds.TryBuildBodyFixedPrimaryFlatPoints(tracks, out List<TrajectoryPoint> rebuilt))
                return false;
            if (rebuilt.Count != flatPoints.Count)
                return false;
            for (int i = 0; i < rebuilt.Count; i++)
            {
                if (!PointBitsEqual(rebuilt[i], flatPoints[i]))
                    return false;
            }
            return true;
        }

        // ------------------------------------------------------------------ write

        internal static WritePlan PlanWrite(Recording rec)
        {
            var plan = new WritePlan
            {
                SectionAuthoritative = TrajectoryTextSidecarCodec.ShouldWriteSectionAuthoritativeTrajectory(rec)
            };
            if (plan.SectionAuthoritative)
                return plan;

            plan.FlatPoints = TrajectoryTextSidecarCodec.GetFlatFallbackPointsForWrite(rec);
            plan.FlatOrbitSegments = rec.OrbitSegments;
            plan.FlatFromBodyFixedPrimary = FlatListMatchesBodyFixedPrimaryRebuild(rec.TrackSections, plan.FlatPoints);
            return plan;
        }

        internal static void Write(string path, Recording rec, int sidecarEpoch)
        {
            Write(path, rec, sidecarEpoch, MaxBodyBytes);
        }

        /// <summary>Writes <paramref name="rec"/> as a format-2 file. A body over
        /// <paramref name="maxBodyBytes"/> is refused with an Error and an exception before
        /// anything is written, so the previous file stays.</summary>
        internal static void Write(string path, Recording rec, int sidecarEpoch, int maxBodyBytes)
        {
            if (rec == null)
                throw new ArgumentNullException(nameof(rec));

            RecordingStore.EnsureCheckpointSectionsForTopLevelOrbitSegments(
                rec,
                markDirty: false,
                context: "TrajectorySidecarV2.Write");
            WritePlan plan = PlanWrite(rec);
            byte[] body = EncodeBody(rec, plan);
            if (body.Length > maxBodyBytes)
            {
                ParsekLog.Error("RecordingStore",
                    $"WriteBinaryTrajectoryFile: recording={rec.RecordingId} version={FormatVersion} " +
                    $"refused body={body.Length} bytes over cap={maxBodyBytes}; previous file kept");
                throw new InvalidOperationException(
                    $"Trajectory sidecar body too large ({body.Length} bytes, cap {maxBodyBytes})");
            }

            byte[] file = AssembleFile(sidecarEpoch, rec.RecordingId, plan.HeaderFlags, body);
            FileIOUtils.SafeWriteBytes(file, path, "RecordingStore");

            if (!RecordingStore.SuppressLogging)
            {
                ParsekLog.Verbose("RecordingStore",
                    $"WriteBinaryTrajectoryFile: recording={rec.RecordingId} version={FormatVersion} " +
                    $"flatRule={DescribeFlatRule(plan.HeaderFlags)} rawBytes={body.Length} storedBytes={file.Length} " +
                    $"points={plan.FlatPoints?.Count ?? 0} originalPoints={rec.Points.Count} " +
                    $"orbitSegments={plan.FlatOrbitSegments?.Count ?? 0} trackSections={rec.TrackSections?.Count ?? 0}");
            }
        }

        /// <summary>The uncompressed body for <paramref name="plan"/>: the v1 body order with
        /// column-encoded point lists. A flat list the plan elides is written with count 0.</summary>
        internal static byte[] EncodeBody(Recording rec, WritePlan plan)
        {
            var table = TrajectorySidecarBinary.BuildStringTable(rec);
            Func<string, int> bodyIndex = table.GetIndex;
            bool flatElided = plan.SectionAuthoritative || plan.FlatFromBodyFixedPrimary;

            using (var stream = new MemoryStream())
            using (var writer = new BinaryWriter(stream, Encoding.UTF8))
            {
                writer.Write(table.Strings.Count);
                for (int i = 0; i < table.Strings.Count; i++)
                    writer.Write(table.Strings[i] ?? string.Empty);

                TrajectoryColumnCodec.Write(writer, flatElided ? null : plan.FlatPoints, bodyIndex);
                TrajectorySidecarBinary.WriteOrbitSegmentList(
                    writer, plan.SectionAuthoritative ? null : plan.FlatOrbitSegments, table, FormatVersion);
                TrajectorySidecarBinary.WritePartEventList(writer, rec.PartEvents, table);
                TrajectorySidecarBinary.WriteFlagEventList(writer, rec.FlagEvents, table);
                TrajectorySidecarBinary.WriteSegmentEventList(writer, rec.SegmentEvents, table);
                WriteTrackSections(writer, rec.TrackSections, table, bodyIndex);
                writer.Flush();
                return stream.ToArray();
            }
        }

        private static void WriteTrackSections(
            BinaryWriter writer,
            List<TrackSection> tracks,
            TrajectorySidecarBinary.BinaryStringTable table,
            Func<string, int> bodyIndex)
        {
            writer.Write(tracks?.Count ?? 0);
            if (tracks == null)
                return;

            for (int i = 0; i < tracks.Count; i++)
            {
                TrackSection track = tracks[i];
                TrajectorySidecarBinary.WriteTrackSectionHeader(writer, track, table);
                TrajectoryColumnCodec.Write(writer, track.frames, bodyIndex);
                TrajectoryColumnCodec.Write(writer, track.bodyFixedFrames, bodyIndex);
                TrajectorySidecarBinary.WriteOrbitSegmentList(writer, track.checkpoints, table, FormatVersion);
            }
        }

        /// <summary>The whole file for a body: header, Deflate stream of the body, CRC of the
        /// header flags byte and the body.</summary>
        internal static byte[] AssembleFile(int sidecarEpoch, string recordingId, byte headerFlags, byte[] body)
        {
            byte[] compressed = Compress(body);
            using (var stream = new MemoryStream())
            using (var writer = new BinaryWriter(stream, Encoding.UTF8))
            {
                TrajectorySidecarBinary.WriteHeaderPrefix(writer, FormatVersion, sidecarEpoch, recordingId);
                writer.Write(headerFlags);
                writer.Write(CodecDeflate);
                writer.Write(body.Length);
                writer.Write(compressed.Length);
                writer.Write(ComputeChecksum(headerFlags, body));
                writer.Write(compressed);
                writer.Flush();
                return stream.ToArray();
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

        // ------------------------------------------------------------------ read

        /// <summary>Reads a format-2 file into <paramref name="rec"/>. The caller
        /// (<see cref="TrajectorySidecarBinary.Read"/>) has probed the header. Every integrity
        /// failure throws <see cref="InvalidDataException"/> whose message starts with its
        /// reason (design 5.3), which the save-time validation reports as
        /// <c>trajectory-payload-invalid</c> and the load path as a sidecar failure.</summary>
        internal static void Read(string path, Recording rec, TrajectorySidecarProbe probe)
        {
            if (rec == null)
                throw new ArgumentNullException(nameof(rec));

            byte[] file = File.ReadAllBytes(path);
            V2Header header = ParseHeader(file, MaxBodyBytes);
            byte[] body = InflateAndVerify(file, header);
            ParseBody(body, rec);
            ApplyFlatRule(rec, header, probe, file.Length);
        }

        /// <summary>Parses and checks the plain header in the order of design 5.3:
        /// unknown flag bits, codec, lengths, body cap.</summary>
        internal static V2Header ParseHeader(byte[] file, int maxBodyBytes)
        {
            var header = new V2Header();
            try
            {
                using (var stream = new MemoryStream(file, false))
                using (var reader = new BinaryReader(stream, Encoding.UTF8))
                {
                    TrajectorySidecarBinary.SkipHeader(reader);
                    header.Flags = reader.ReadByte();
                    header.Codec = reader.ReadByte();
                    header.UncompressedLength = reader.ReadInt32();
                    header.CompressedLength = reader.ReadInt32();
                    header.Crc = reader.ReadUInt32();
                    header.BodyOffset = (int)stream.Position;
                }
            }
            catch (EndOfStreamException)
            {
                throw Invalid(ReasonLengthMismatch, "header truncated (file=" + file.Length + " bytes)");
            }

            if ((header.Flags & ~HeaderFlagsKnownBits) != 0)
                throw Invalid(ReasonHeaderFlagsUnknown, "flags=0x" + header.Flags.ToString("X2", CultureInfo.InvariantCulture));
            if (header.Codec != CodecDeflate)
                throw Invalid(ReasonCodecUnsupported, "codec=" + header.Codec.ToString(CultureInfo.InvariantCulture));
            long left = file.Length - header.BodyOffset;
            if (header.CompressedLength <= 0 || header.CompressedLength != left || header.UncompressedLength <= 0)
            {
                throw Invalid(ReasonLengthMismatch,
                    "compressedLength=" + header.CompressedLength + " bytesLeft=" + left +
                    " uncompressedLength=" + header.UncompressedLength);
            }
            if (header.UncompressedLength > maxBodyBytes)
                throw Invalid(ReasonBodyTooLarge, "uncompressedLength=" + header.UncompressedLength + " cap=" + maxBodyBytes);
            return header;
        }

        /// <summary>CRC-32 over the header flags byte followed by the uncompressed body. The
        /// flags decide which flat lists the reader rebuilds, so a flipped flag bit must fail
        /// the check like a flipped body bit, never decode as a file with an empty list.</summary>
        internal static uint ComputeChecksum(byte headerFlags, byte[] body)
        {
            uint state = Crc32.Append(Crc32.Start, headerFlags);
            return Crc32.Finish(Crc32.Append(state, body, 0, body.Length));
        }

        /// <summary>Inflates the body, never past one byte over the declared length, and checks
        /// the length and the CRC.</summary>
        internal static byte[] InflateAndVerify(byte[] file, V2Header header)
        {
            byte[] body;
            try
            {
                body = Inflate(file, header.BodyOffset, header.CompressedLength, header.UncompressedLength);
            }
            catch (InvalidDataException ex)
            {
                throw Invalid(ReasonInflateFailed, ex.Message);
            }
            catch (IOException ex)
            {
                throw Invalid(ReasonInflateFailed, ex.Message);
            }

            if (body.Length != header.UncompressedLength)
            {
                throw Invalid(ReasonInflatedLengthMismatch,
                    "declared=" + header.UncompressedLength + " inflated" +
                    (body.Length > header.UncompressedLength ? ">" : "=") + body.Length);
            }

            uint crc = ComputeChecksum(header.Flags, body);
            if (crc != header.Crc)
            {
                throw Invalid(ReasonCrcMismatch,
                    "stored=0x" + header.Crc.ToString("X8", CultureInfo.InvariantCulture) +
                    " computed=0x" + crc.ToString("X8", CultureInfo.InvariantCulture));
            }
            return body;
        }

        private static byte[] Inflate(byte[] file, int offset, int count, int declaredLength)
        {
            using (var input = new MemoryStream(file, offset, count, false))
            using (var inflater = new DeflateStream(input, CompressionMode.Decompress))
            using (var output = new MemoryStream())
            {
                var buffer = new byte[InflateChunkBytes];
                while (output.Length <= declaredLength)
                {
                    int read = inflater.Read(buffer, 0, buffer.Length);
                    if (read <= 0)
                        break;
                    output.Write(buffer, 0, read);
                }
                return output.ToArray();
            }
        }

        /// <summary>Parses the inflated body into <paramref name="rec"/>'s lists. The body must
        /// be consumed exactly.</summary>
        internal static void ParseBody(byte[] body, Recording rec)
        {
            using (var stream = new MemoryStream(body, false))
            using (var reader = new BinaryReader(stream, Encoding.UTF8))
            {
                try
                {
                    List<string> strings = TrajectorySidecarBinary.ReadStringTable(reader);
                    Func<int, string> bodyName = index => LookupString(strings, index);
                    rec.Points.Clear();
                    rec.OrbitSegments.Clear();
                    rec.PartEvents.Clear();
                    rec.FlagEvents.Clear();
                    rec.SegmentEvents.Clear();
                    rec.TrackSections.Clear();

                    TrajectoryColumnCodec.Read(reader, rec.Points, bodyName);
                    TrajectorySidecarBinary.ReadOrbitSegmentList(reader, rec.OrbitSegments, strings, FormatVersion);
                    TrajectorySidecarBinary.ReadPartEventList(reader, rec.PartEvents, strings);
                    TrajectorySidecarBinary.ReadFlagEventList(reader, rec.FlagEvents, strings);
                    TrajectorySidecarBinary.ReadSegmentEventList(reader, rec.SegmentEvents, strings);
                    ReadTrackSections(reader, rec.TrackSections, strings, bodyName);
                }
                catch (EndOfStreamException ex)
                {
                    throw Invalid(ReasonTruncatedBody, ex.Message);
                }

                if (stream.Position != stream.Length)
                {
                    throw Invalid(ReasonTrailingBytes,
                        "consumed=" + stream.Position + " body=" + stream.Length);
                }
            }
        }

        private static void ReadTrackSections(
            BinaryReader reader, List<TrackSection> tracks, List<string> strings, Func<int, string> bodyName)
        {
            int count = TrajectorySidecarBinary.ReadBoundedCount(reader, 1, "track-sections");
            for (int i = 0; i < count; i++)
            {
                TrackSection track = TrajectorySidecarBinary.ReadTrackSectionHeader(reader, strings);
                TrajectoryColumnCodec.Read(reader, track.frames, bodyName);
                TrajectoryColumnCodec.Read(reader, track.bodyFixedFrames, bodyName);
                TrajectorySidecarBinary.ReadOrbitSegmentList(reader, track.checkpoints, strings, FormatVersion);
                tracks.Add(track);
            }
        }

        private static string LookupString(List<string> strings, int index)
        {
            if (index < 0 || index >= strings.Count)
                throw new InvalidDataException("String table index out of range: " + index);
            return strings[index];
        }

        /// <summary>Validates the flat-list flags against what the body holds and runs the
        /// rebuild, heal and monotonic steps the v1 reader runs, in the same order.</summary>
        internal static void ApplyFlatRule(Recording rec, V2Header header, TrajectorySidecarProbe probe, int storedBytes)
        {
            bool sectionAuthoritative = (header.Flags & HeaderFlagSectionAuthoritative) != 0;
            bool fromBodyFixed = (header.Flags & HeaderFlagFlatFromBodyFixedPrimary) != 0;
            string invalid = DescribeInvalidFlags(
                sectionAuthoritative, fromBodyFixed, rec.Points.Count, rec.OrbitSegments.Count);
            if (invalid != null)
                throw Invalid(ReasonHeaderFlagsInvalid, invalid);

            if (fromBodyFixed)
            {
                if (!FrozenFlatRebuilds.TryBuildBodyFixedPrimaryFlatPoints(rec.TrackSections, out List<TrajectoryPoint> rebuilt))
                    throw Invalid(ReasonHeaderFlagsInvalid, "body-fixed primary rebuild unavailable");
                rec.Points.AddRange(rebuilt);
            }

            int prePoints = rec.Points.Count;
            bool healed = false;
            if (!sectionAuthoritative && rec.TrackSections.Count > 0)
            {
                // Same in-memory heal as the v1 branch (markDirty: false keeps the file and
                // its epoch untouched).
                healed = TrajectoryTextSidecarCodec.TryHealMalformedFlatFallbackTrajectoryFromTrackSections(
                    rec, allowRelativeSections: true, markDirty: false);
            }

            rec.RecordingFormatVersion = probe.FormatVersion;
            rec.RecordingSchemaGeneration = probe.SchemaGeneration;
            if (string.IsNullOrEmpty(rec.RecordingId))
                rec.RecordingId = probe.RecordingId;

            if (sectionAuthoritative)
            {
                FrozenFlatRebuilds.RebuildPointsFromTrackSections(rec.TrackSections, rec.Points);
                FrozenFlatRebuilds.RebuildOrbitSegmentsFromTrackSections(rec.TrackSections, rec.OrbitSegments);
            }

            if (!RecordingStore.SuppressLogging)
            {
                ParsekLog.Verbose("RecordingStore",
                    $"ReadBinaryTrajectoryFile: recording={rec.RecordingId} version={probe.FormatVersion} " +
                    $"flatRule={DescribeFlatRule(header.Flags)} rawBytes={header.UncompressedLength} " +
                    $"storedBytes={storedBytes} prePoints={prePoints} points={rec.Points.Count} " +
                    $"orbitSegments={rec.OrbitSegments.Count} trackSections={rec.TrackSections.Count} " +
                    $"healed={(healed ? "true" : "false")}");
            }

            int droppedNonMonotonic = TrajectoryTextSidecarCodec.DropNonMonotonicTrajectoryPoints(rec.Points);
            if (droppedNonMonotonic > 0)
            {
                ParsekLog.Warn("RecordingStore",
                    $"ReadBinaryTrajectoryFile: recording={rec.RecordingId} dropped {droppedNonMonotonic} " +
                    "non-monotonic flat trajectory point(s) on load (#419-class)");
            }
        }

        /// <summary>Null when the flags agree with the body, else why not: a correct writer
        /// sets at most one flat rule and writes the lists it elides with count 0.</summary>
        internal static string DescribeInvalidFlags(
            bool sectionAuthoritative, bool fromBodyFixed, int storedPoints, int storedOrbitSegments)
        {
            if (sectionAuthoritative && fromBodyFixed)
                return "both flat rules set";
            if ((sectionAuthoritative || fromBodyFixed) && storedPoints != 0)
                return "flat points stored (" + storedPoints + ") under a rebuild rule";
            if (sectionAuthoritative && storedOrbitSegments != 0)
                return "flat orbit segments stored (" + storedOrbitSegments + ") under section-authoritative";
            return null;
        }

        private static InvalidDataException Invalid(string reason, string detail)
        {
            return new InvalidDataException(reason + ": " + detail);
        }

        /// <summary>
        /// The flat-list rebuilds a format-2 file is decoded with. They are frozen copies of
        /// the v1-era helpers in <see cref="TrajectoryTextSidecarCodec"/>
        /// (RebuildPointsFromTrackSections, RebuildOrbitSegmentsFromTrackSections and
        /// TryBuildBodyFixedPrimaryFlatPointsForRelativeSections without its flat-tail step),
        /// so a later change there cannot change what an existing file decodes to. Never edit
        /// them: a different rebuild is a new format number. Their text is pinned by
        /// TrajectorySidecarV2Tests (source gate).
        /// </summary>
        internal static class FrozenFlatRebuilds
        {
            // FROZEN-REBUILDS-BEGIN
            internal static int RebuildPointsFromTrackSections(List<TrackSection> tracks, List<TrajectoryPoint> points)
            {
                points.Clear();
                if (tracks == null || tracks.Count == 0)
                    return 0;

                int dedupedBoundaryCopies = 0;
                for (int t = 0; t < tracks.Count; t++)
                {
                    if (tracks[t].frames == null)
                        continue;

                    for (int i = 0; i < tracks[t].frames.Count; i++)
                    {
                        var pt = tracks[t].frames[i];
                        if (points.Count > 0 && TrajectoryPointEquals(points[points.Count - 1], pt))
                        {
                            dedupedBoundaryCopies++;
                            continue;
                        }

                        points.Add(pt);
                    }
                }

                return dedupedBoundaryCopies;
            }

            internal static int RebuildOrbitSegmentsFromTrackSections(List<TrackSection> tracks, List<OrbitSegment> orbitSegments)
            {
                orbitSegments.Clear();
                if (tracks == null || tracks.Count == 0)
                    return 0;

                int dedupedCopies = 0;
                for (int t = 0; t < tracks.Count; t++)
                {
                    if (tracks[t].referenceFrame != ReferenceFrame.OrbitalCheckpoint || tracks[t].checkpoints == null)
                        continue;

                    for (int i = 0; i < tracks[t].checkpoints.Count; i++)
                    {
                        var seg = tracks[t].checkpoints[i];
                        if (orbitSegments.Count > 0 && OrbitSegmentEquals(orbitSegments[orbitSegments.Count - 1], seg))
                        {
                            dedupedCopies++;
                            continue;
                        }

                        orbitSegments.Add(seg);
                    }
                }

                return dedupedCopies;
            }

            internal static bool TryBuildBodyFixedPrimaryFlatPoints(
                List<TrackSection> tracks,
                out List<TrajectoryPoint> points)
            {
                points = new List<TrajectoryPoint>();
                if (tracks == null || tracks.Count == 0)
                    return false;

                bool sawRelativeSection = false;
                for (int t = 0; t < tracks.Count; t++)
                {
                    TrackSection section = tracks[t];
                    if (IsPayloadFreeTrackSection(section))
                        continue;

                    List<TrajectoryPoint> sectionPoints = null;
                    switch (section.referenceFrame)
                    {
                        case ReferenceFrame.Absolute:
                            sectionPoints = section.frames;
                            break;

                        case ReferenceFrame.Relative:
                            sawRelativeSection = true;
                            sectionPoints = section.bodyFixedFrames;
                            break;

                        case ReferenceFrame.OrbitalCheckpoint:
                            sectionPoints = section.frames;
                            break;
                    }

                    if (section.referenceFrame == ReferenceFrame.Absolute
                        || section.referenceFrame == ReferenceFrame.Relative)
                    {
                        if (sectionPoints == null || sectionPoints.Count == 0)
                            return false;
                    }

                    AppendDedupedTrajectoryPoints(points, sectionPoints);
                }

                if (!sawRelativeSection || points.Count == 0)
                    return false;

                return TrajectoryPointListIsMonotonicNonDecreasing(points);
            }

            private static bool IsPayloadFreeTrackSection(TrackSection section)
            {
                return (section.frames == null || section.frames.Count == 0)
                    && (section.bodyFixedFrames == null || section.bodyFixedFrames.Count == 0)
                    && (section.checkpoints == null || section.checkpoints.Count == 0);
            }

            private static void AppendDedupedTrajectoryPoints(
                List<TrajectoryPoint> target,
                List<TrajectoryPoint> source)
            {
                if (target == null || source == null)
                    return;

                for (int i = 0; i < source.Count; i++)
                {
                    if (target.Count > 0 && TrajectoryPointEquals(target[target.Count - 1], source[i]))
                        continue;
                    target.Add(source[i]);
                }
            }

            private static bool TrajectoryPointListIsMonotonicNonDecreasing(List<TrajectoryPoint> points)
            {
                for (int i = 1; i < points.Count; i++)
                {
                    if (points[i].ut < points[i - 1].ut)
                        return false;
                }

                return true;
            }

            private static bool TrajectoryPointEquals(TrajectoryPoint a, TrajectoryPoint b)
            {
                return a.ut == b.ut
                    && a.latitude == b.latitude
                    && a.longitude == b.longitude
                    && a.altitude == b.altitude
                    && a.rotation.x == b.rotation.x
                    && a.rotation.y == b.rotation.y
                    && a.rotation.z == b.rotation.z
                    && a.rotation.w == b.rotation.w
                    && a.velocity.x == b.velocity.x
                    && a.velocity.y == b.velocity.y
                    && a.velocity.z == b.velocity.z
                    && a.bodyName == b.bodyName
                    && a.funds == b.funds
                    && a.science == b.science
                    && a.reputation == b.reputation;
            }

            private static bool OrbitSegmentEquals(OrbitSegment a, OrbitSegment b)
            {
                return a.startUT == b.startUT
                    && a.endUT == b.endUT
                    && a.inclination == b.inclination
                    && a.eccentricity == b.eccentricity
                    && a.semiMajorAxis == b.semiMajorAxis
                    && a.longitudeOfAscendingNode == b.longitudeOfAscendingNode
                    && a.argumentOfPeriapsis == b.argumentOfPeriapsis
                    && a.meanAnomalyAtEpoch == b.meanAnomalyAtEpoch
                    && a.epoch == b.epoch
                    && a.bodyName == b.bodyName
                    && a.isPredicted == b.isPredicted
                    && a.orbitalFrameRotation.x == b.orbitalFrameRotation.x
                    && a.orbitalFrameRotation.y == b.orbitalFrameRotation.y
                    && a.orbitalFrameRotation.z == b.orbitalFrameRotation.z
                    && a.orbitalFrameRotation.w == b.orbitalFrameRotation.w
                    && a.angularVelocity.x == b.angularVelocity.x
                    && a.angularVelocity.y == b.angularVelocity.y
                    && a.angularVelocity.z == b.angularVelocity.z;
            }
            // FROZEN-REBUILDS-END
        }
    }
}
