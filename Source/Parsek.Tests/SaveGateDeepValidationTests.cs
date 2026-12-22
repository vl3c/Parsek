using System;
using System.Collections.Generic;
using System.IO;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// P2 follow-up on PR #838 (recording/rendering v0 reset): the save-time
    /// gate <see cref="RecordingSidecarStore.AreRecordingFilesCurrentForSave"/> used
    /// header-only probes for trajectory and snapshot sidecars. A .prec
    /// truncated past the header, or a .craft with a valid header but a bad
    /// payload checksum, still passed certification, so OnSave serialized
    /// tree metadata referencing a corrupt sidecar and the next load marked
    /// the recording SidecarLoadFailed and dropped it.
    ///
    /// The gate now runs a full-payload validation pass: trajectory via a
    /// scratch decode into a throwaway payload, snapshots via TryLoad which
    /// runs CRC32 over the decompressed payload (SnapshotSidecarCodec line
    /// 180). Failure surfaces as <c>trajectory-payload-invalid</c> /
    /// <c>snapshot-{label}-payload-invalid</c>, forcing the caller in
    /// ParsekScenario.EnsureRecordingFilesCurrentForSave to rewrite from
    /// the in-memory rec instead of certifying a known-bad sidecar.
    /// </summary>
    [Collection("Sequential")]
    public class SaveGateDeepValidationTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();
        private readonly string tempDir;

        public SaveGateDeepValidationTests()
        {
            RecordingStore.SuppressLogging = true;
            RecordingStore.ResetForTesting();
            RecordingSidecarStore.WriteReadableSidecarMirrorsOverrideForTesting = false;
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = false;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);

            tempDir = Path.Combine(
                Path.GetTempPath(),
                "parsek-savegate-deep-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
            RecordingStore.SuppressLogging = true;
            RecordingSidecarStore.WriteReadableSidecarMirrorsOverrideForTesting = null;
            RecordingStore.ResetForTesting();

            if (Directory.Exists(tempDir))
            {
                try { Directory.Delete(tempDir, true); }
                catch { }
            }
        }

        private Recording BuildRecording(string id)
        {
            var rec = new Recording
            {
                RecordingId = id,
                // The corruption cells below poke byte offsets of the row-layout (PSK0 v1) body,
                // the codec every recording committed before the column layout keeps; the column
                // body's own bounded-count and truncation cells are in TrajectorySidecarV2Tests.
                RecordingFormatVersion = TrajectorySidecarBinary.V1FormatVersion,
                RecordingSchemaGeneration = RecordingStore.CurrentRecordingSchemaGeneration,
                SidecarEpoch = 1,
            };
            var p0 = new TrajectoryPoint
            {
                ut = 1.0, latitude = 0.0, longitude = 0.0, altitude = 0.0,
                bodyName = "Kerbin",
            };
            var p1 = new TrajectoryPoint
            {
                ut = 2.0, latitude = 0.0, longitude = 0.0, altitude = 100.0,
                bodyName = "Kerbin",
            };
            rec.Points.Add(p0);
            rec.Points.Add(p1);
            rec.TrackSections.Add(new TrackSection
            {
                environment = SegmentEnvironment.Atmospheric,
                referenceFrame = ReferenceFrame.Absolute,
                startUT = p0.ut,
                endUT = p1.ut,
                source = TrackSectionSource.Active,
                frames = new List<TrajectoryPoint> { p0, p1 },
                checkpoints = new List<OrbitSegment>(),
            });
            return rec;
        }

        private (string precPath, string vesselPath, string ghostPath) WriteFreshSidecars(Recording rec)
        {
            string precPath = Path.Combine(tempDir, rec.RecordingId + ".prec");
            string vesselPath = Path.Combine(tempDir, rec.RecordingId + "_vessel.craft");
            string ghostPath = Path.Combine(tempDir, rec.RecordingId + "_ghost.craft");
            bool wrote = RecordingSidecarStore.SaveRecordingFilesToPathsForTesting(
                rec, precPath, vesselPath, ghostPath, incrementEpoch: false);
            Assert.True(wrote, "fixture save must succeed");
            return (precPath, vesselPath, ghostPath);
        }

        [Fact]
        public void Intact_Sidecars_Pass_DeepValidation()
        {
            var rec = BuildRecording("intact");
            var (precPath, vesselPath, ghostPath) = WriteFreshSidecars(rec);

            bool current = RecordingSidecarStore.AreRecordingFilesCurrentAtPaths(
                rec, precPath, vesselPath, ghostPath, out string reason);

            Assert.True(current,
                "intact sidecars must pass save-gate certification; reason=" + (reason ?? "<null>"));
            Assert.Null(reason);
        }

        // --- Trajectory payload validation ---

        // Helper: pick a truncation length that preserves the entire .prec
        // header (so TryProbeTrajectorySidecar still succeeds) but cuts the
        // payload. Header layout is documented at
        // TrajectorySidecarBinary.Write: 4-byte magic + 4-byte version +
        // 4-byte schemaGeneration + 4-byte epoch + length-prefixed string
        // recording-id (BinaryReader-style 7-bit-encoded length). Probing
        // the file first tells us how many bytes the header consumed; the
        // section-auth flag byte and string-table-count int land
        // immediately after, so truncating to (headerEnd + 2) leaves the
        // header intact but cuts into the flag/string-table region.
        private static int FindPostHeaderTruncationLength(string precPath)
        {
            using (var fs = new FileStream(precPath, FileMode.Open, FileAccess.Read, FileShare.Read))
            using (var reader = new System.IO.BinaryReader(fs, System.Text.Encoding.UTF8))
            {
                fs.Position += 4;                // magic
                reader.ReadInt32();              // version
                reader.ReadInt32();              // schemaGeneration
                reader.ReadInt32();              // epoch
                reader.ReadString();             // recording id
                return (int)fs.Position + 2;
            }
        }

        [Fact]
        public void TruncatedTrajectoryPayload_PastHeader_FailsSaveGate()
        {
            var rec = BuildRecording("trunc-id");
            var (precPath, vesselPath, ghostPath) = WriteFreshSidecars(rec);

            int truncateTo = FindPostHeaderTruncationLength(precPath);
            long origLen = new FileInfo(precPath).Length;
            Assert.True(origLen > truncateTo,
                "fixture must produce a .prec longer than the header so truncation removes payload");
            using (var fs = new FileStream(precPath, FileMode.Open, FileAccess.Write, FileShare.None))
            {
                fs.SetLength(truncateTo);
            }

            // Sanity: the header probe by itself should still succeed
            // (truncation didn't remove the header). The bug exists
            // because the save gate stopped at this probe.
            TrajectorySidecarProbe probe;
            bool probeOk = RecordingSidecarStore.TryProbeTrajectorySidecar(precPath, out probe);
            Assert.True(probeOk && probe.Supported,
                "header probe must still pass on a header-only truncation; this is the bug surface");

            // Save gate must now reject the truncated payload.
            bool current = RecordingSidecarStore.AreRecordingFilesCurrentAtPaths(
                rec, precPath, vesselPath, ghostPath, out string reason);

            Assert.False(current, "truncated trajectory payload must fail save-gate certification");
            Assert.NotNull(reason);
            Assert.StartsWith("trajectory-payload-invalid", reason);
        }

        [Fact]
        public void TryValidatePayload_DirectCall_DetectsTruncation()
        {
            var rec = BuildRecording("trunc-dir");
            var (precPath, _, _) = WriteFreshSidecars(rec);

            int truncateTo = FindPostHeaderTruncationLength(precPath);
            using (var fs = new FileStream(precPath, FileMode.Open, FileAccess.Write, FileShare.None))
            {
                fs.SetLength(truncateTo);
            }

            TrajectorySidecarProbe probe;
            Assert.True(RecordingSidecarStore.TryProbeTrajectorySidecar(precPath, out probe));
            Assert.True(probe.Supported);

            bool ok = TrajectorySidecarBinary.TryValidatePayload(precPath, probe, out string reason);
            Assert.False(ok);
            Assert.NotNull(reason);
        }

        [Fact]
        public void CorruptStringTableCount_FailsSaveGate_NoExceptionPropagated()
        {
            // The reader's pre-fix narrow catch covered EndOfStream /
            // Format / Argument / IO only. Several reader-thrown
            // exception types (InvalidDataException from
            // ReadIndexedString string-table OOR, OutOfMemoryException /
            // OverflowException from list-capacity ints, etc.) escaped
            // the gate and aborted OnSave at
            // AreRecordingFilesCurrentForSave instead of returning
            // trajectory-payload-invalid and letting the rewrite/skip
            // path run. The broadened catch (TryValidatePayload now
            // catches all Exception) must classify any reader throw as
            // payload-invalid.
            //
            // To exercise that contract reliably, overwrite the int32
            // immediately after the section-auth flag byte. That field
            // is the string-table count. A value of 0x7FFFFFFF (~2B)
            // drives `new List<string>(count)` to attempt a ~16GB single
            // allocation on .NET Framework, which trips the 2GB
            // single-object cap and surfaces as OutOfMemoryException.
            // OOM was NOT in the pre-fix narrow catch -- this is the
            // exact case where the bug shipped.
            var rec = BuildRecording("strtab-cnt");
            var (precPath, _, _) = WriteFreshSidecars(rec);

            byte[] all = File.ReadAllBytes(precPath);
            int writePos;
            using (var ms = new MemoryStream(all))
            using (var br = new BinaryReader(ms, System.Text.Encoding.UTF8))
            {
                ms.Position += 4;       // magic
                br.ReadInt32();         // version
                br.ReadInt32();         // schemaGeneration
                br.ReadInt32();         // epoch
                br.ReadString();        // recording id
                br.ReadByte();          // section-auth flag
                writePos = (int)ms.Position;     // string-table count int32 starts here
            }
            Assert.True(writePos + 4 <= all.Length,
                "fixture must have a writable int32 region for the string-table count");
            byte[] corrupt = BitConverter.GetBytes(0x7FFFFFFF);
            Buffer.BlockCopy(corrupt, 0, all, writePos, 4);
            File.WriteAllBytes(precPath, all);

            TrajectorySidecarProbe probe;
            Assert.True(RecordingSidecarStore.TryProbeTrajectorySidecar(precPath, out probe));
            Assert.True(probe.Supported);

            // Contract: TryValidatePayload must NOT throw, even when the
            // inner Decode raises a non-EOS/Format/Argument/IO exception.
            // It must return false with a structured reason so the save
            // gate falls through to the rewrite/skip path in
            // EnsureRecordingFilesCurrentForSave.
            Exception leaked = Record.Exception(() =>
            {
                TrajectorySidecarBinary.TryValidatePayload(precPath, probe, out _);
            });
            Assert.Null(leaked);

            bool ok = TrajectorySidecarBinary.TryValidatePayload(precPath, probe, out string reason);
            Assert.False(ok);
            Assert.NotNull(reason);
            // And the same exception type must NOT propagate through
            // the save gate either.
            bool current = RecordingSidecarStore.AreRecordingFilesCurrentAtPaths(
                rec, precPath, /*vesselPath*/ precPath + ".nonexistent", /*ghostPath*/ precPath + ".nonexistent", out string gateReason);
            Assert.False(current);
            Assert.NotNull(gateReason);
            Assert.StartsWith("trajectory-payload-invalid", gateReason);
        }

        [Fact]
        public void LargeButAllocatableCount_RejectedByBoundedReadCount()
        {
            // Reviewer concern: catching OutOfMemoryException after
            // `new List<T>(count)` only works because .NET Framework
            // immediately rejects 0x7FFFFFFF at the array-dimension cap.
            // A corrupted count that is "large but allocatable" -- e.g.
            // 100 million -- would succeed the allocation, consume
            // hundreds of MB or more, and only fail far later when the
            // per-entry reads run out of file. The reader must validate
            // counts up front against the remaining file size and refuse
            // any value that cannot fit even one byte per element.
            //
            // Construction: overwrite the string-table count int32 with
            // 100_000_000 (well below 0x7FFFFFFF so a runtime cap would
            // not save us). The fixture file is well under 100 MB so
            // 100M entries cannot fit; ReadBoundedCount must throw
            // InvalidDataException with the "exceeds remaining-bytes-
            // based bound" message before any allocation happens.
            var rec = BuildRecording("largecount");
            var (precPath, _, _) = WriteFreshSidecars(rec);

            byte[] all = File.ReadAllBytes(precPath);
            int writePos;
            using (var ms = new MemoryStream(all))
            using (var br = new BinaryReader(ms, System.Text.Encoding.UTF8))
            {
                ms.Position += 4;
                br.ReadInt32(); br.ReadInt32(); br.ReadInt32();
                br.ReadString();
                br.ReadByte();
                writePos = (int)ms.Position;
            }
            const int largeButAllocatable = 100_000_000;
            byte[] corrupt = BitConverter.GetBytes(largeButAllocatable);
            Buffer.BlockCopy(corrupt, 0, all, writePos, 4);
            File.WriteAllBytes(precPath, all);

            // Sanity: the file is much smaller than 100M bytes so 100M
            // entries (at >=1 byte each) cannot possibly fit. This is
            // the precondition that ReadBoundedCount must enforce.
            Assert.True(all.Length < largeButAllocatable,
                "fixture must be smaller than the corrupted count for the bound to fire");

            TrajectorySidecarProbe probe;
            Assert.True(RecordingSidecarStore.TryProbeTrajectorySidecar(precPath, out probe));
            Assert.True(probe.Supported);

            // Validate up front: no exception escapes, the gate rejects,
            // and the structured reason carries the bound-violation
            // signature (payload-data-invalid classifies
            // InvalidDataException from ReadBoundedCount).
            bool ok = TrajectorySidecarBinary.TryValidatePayload(precPath, probe, out string reason);
            Assert.False(ok);
            Assert.NotNull(reason);
            Assert.Contains("payload-data-invalid", reason);
            Assert.Contains("string-table", reason);
        }

        [Fact]
        public void NegativeCount_RejectedByBoundedReadCount()
        {
            // A corrupted count of -1 would previously hit
            // `new List<string>(-1)` which raises
            // ArgumentOutOfRangeException -- caught by the earlier
            // narrow catch only because ArgumentOutOfRangeException
            // inherits from ArgumentException. ReadBoundedCount now
            // rejects negative values up front with a clearer
            // InvalidDataException message instead of relying on List's
            // ctor throw.
            var rec = BuildRecording("negcount");
            var (precPath, _, _) = WriteFreshSidecars(rec);

            byte[] all = File.ReadAllBytes(precPath);
            int writePos;
            using (var ms = new MemoryStream(all))
            using (var br = new BinaryReader(ms, System.Text.Encoding.UTF8))
            {
                ms.Position += 4;
                br.ReadInt32(); br.ReadInt32(); br.ReadInt32();
                br.ReadString();
                br.ReadByte();
                writePos = (int)ms.Position;
            }
            byte[] corrupt = BitConverter.GetBytes(-1);
            Buffer.BlockCopy(corrupt, 0, all, writePos, 4);
            File.WriteAllBytes(precPath, all);

            TrajectorySidecarProbe probe;
            Assert.True(RecordingSidecarStore.TryProbeTrajectorySidecar(precPath, out probe));

            bool ok = TrajectorySidecarBinary.TryValidatePayload(precPath, probe, out string reason);
            Assert.False(ok);
            Assert.NotNull(reason);
            Assert.Contains("payload-data-invalid", reason);
            Assert.Contains("negative", reason);
        }

        // --- Snapshot payload validation ---

        [Fact]
        public void BitFlippedSnapshotPayload_FailsSaveGate()
        {
            var rec = BuildRecording("snap-bitflip");
            // Vessel snapshot present so the save gate will check the vessel .craft.
            rec.VesselSnapshot = new ConfigNode("VESSEL_SNAPSHOT");
            rec.VesselSnapshot.AddValue("dummy", "value");
            var (precPath, vesselPath, ghostPath) = WriteFreshSidecars(rec);

            // Flip a byte deep inside the compressed payload. The snapshot
            // codec header is: 4-byte magic + 4-byte version + 4-byte
            // schemaGeneration + 4-byte codec + 4-byte uncompressedLen +
            // 4-byte compressedLen + 4-byte checksum = 28 bytes. Skip well
            // past that into the compressed-payload body so the header
            // probe still succeeds but TryLoad's CRC32 check fails.
            byte[] bytes = File.ReadAllBytes(vesselPath);
            Assert.True(bytes.Length > 40, "fixture snapshot must have compressed payload past the header");
            int flipOffset = 40;
            bytes[flipOffset] ^= 0xFF;
            File.WriteAllBytes(vesselPath, bytes);

            // Sanity: probe still passes (header is intact).
            SnapshotSidecarProbe probe;
            bool probeOk = SnapshotSidecarCodec.TryProbe(vesselPath, out probe);
            Assert.True(probeOk && probe.Supported,
                "header probe must still pass on a payload-only bit flip; this is the bug surface");

            // Save gate must reject the bit-flipped snapshot payload.
            bool current = RecordingSidecarStore.AreRecordingFilesCurrentAtPaths(
                rec, precPath, vesselPath, ghostPath, out string reason);

            Assert.False(current, "bit-flipped snapshot payload must fail save-gate certification");
            Assert.NotNull(reason);
            Assert.StartsWith("snapshot-vessel-payload-invalid", reason);
        }

        [Fact]
        public void MissingSnapshot_WhenNotExpected_StillPasses()
        {
            // Recording has no vessel/ghost snapshots in memory, so the gate
            // should not require .craft files to exist.
            var rec = BuildRecording("snap-not-expected");
            var (precPath, vesselPath, ghostPath) = WriteFreshSidecars(rec);
            // Delete the snapshot files; they weren't expected to exist.
            if (File.Exists(vesselPath)) File.Delete(vesselPath);
            if (File.Exists(ghostPath)) File.Delete(ghostPath);

            bool current = RecordingSidecarStore.AreRecordingFilesCurrentAtPaths(
                rec, precPath, vesselPath, ghostPath, out string reason);

            Assert.True(current,
                "missing snapshots are acceptable when the recording carries no in-memory snapshot; reason=" + (reason ?? "<null>"));
        }

        // --- End-to-end: corrupt payload triggers rewrite, rewrite repairs ---

        [Fact]
        public void Resave_AfterCorruption_RewritesAndRecertifies()
        {
            var rec = BuildRecording("rewrite-heals");
            var (precPath, vesselPath, ghostPath) = WriteFreshSidecars(rec);

            // Corrupt the .prec payload.
            using (var fs = new FileStream(precPath, FileMode.Open, FileAccess.Write, FileShare.None))
            {
                fs.SetLength(32);
            }

            // Verify the gate now rejects.
            Assert.False(RecordingSidecarStore.AreRecordingFilesCurrentAtPaths(
                rec, precPath, vesselPath, ghostPath, out string preReason));
            Assert.StartsWith("trajectory-payload-invalid", preReason);

            // Resave from in-memory rec (mirrors EnsureRecordingFilesCurrentForSave's
            // rewrite branch in ParsekScenario).
            Assert.True(RecordingSidecarStore.SaveRecordingFilesToPathsForTesting(
                rec, precPath, vesselPath, ghostPath, incrementEpoch: false));

            // Gate must now certify the rewritten sidecars.
            Assert.True(RecordingSidecarStore.AreRecordingFilesCurrentAtPaths(
                rec, precPath, vesselPath, ghostPath, out string postReason),
                "rewritten sidecars must re-certify; reason=" + (postReason ?? "<null>"));
            Assert.Null(postReason);
        }
    }
}
