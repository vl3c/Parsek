using System;
using System.Collections.Generic;
using System.IO;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// A sidecar file another program holds for a moment (a virus scanner, an indexer) is
    /// waited for, within one budget a whole save or load shares (<see cref="SidecarLockRetry"/>).
    /// The holds are injected through the batch's file-operation seam so the tests behave the
    /// same on Windows and under mono; one test per path takes a real FileShare.None lock on
    /// Windows.
    /// </summary>
    [Collection("Sequential")]
    public class SidecarLockRetryTests : IDisposable
    {
        private const int SharingViolation = unchecked((int)0x80070020);
        private readonly List<string> logLines = new List<string>();
        private readonly string dir;
        private readonly bool priorStoreSuppress;
        private int waits;

        public SidecarLockRetryTests()
        {
            priorStoreSuppress = RecordingStore.SuppressLogging;
            RecordingStore.SuppressLogging = false;
            ParsekLog.ResetTestOverrides();
            RecordingStore.ResetForTesting();
            SidecarLockRetry.ResetForTesting();
            SidecarFileCommitBatch.BeforeFileOperationForTesting = null;
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            SidecarLockRetry.WaitForTesting = ms => waits++;
            dir = Path.Combine(Path.GetTempPath(), "parsek-lockretry-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            RecordingPaths.SaveRootOverrideForTesting = dir;
        }

        public void Dispose()
        {
            SidecarFileCommitBatch.BeforeFileOperationForTesting = null;
            SidecarLockRetry.ResetForTesting();
            RecordingPaths.SaveRootOverrideForTesting = null;
            try { Directory.Delete(dir, true); } catch { }
            ParsekLog.ResetTestOverrides();
            RecordingStore.ResetForTesting();
            RecordingStore.SuppressLogging = priorStoreSuppress;
            ParsekLog.SuppressLogging = true;
        }

        private static bool IsWindows => Environment.OSVersion.Platform == PlatformID.Win32NT;

        /// <summary>A save's or a load's scope, closed and logged as the game does in its finally.</summary>
        private sealed class TestScope : IDisposable
        {
            internal TestScope(string name) { SidecarLockRetry.BeginScope(name); }
            public void Dispose() { ParsekScenario.LogSidecarLockSummary(SidecarLockRetry.EndScope()); }
        }

        private string Head(string name, string content)
        {
            string path = Path.Combine(dir, name);
            if (content != null)
                File.WriteAllText(path, content);
            return path;
        }

        private static SidecarFileCommitBatch.StagedChange StageText(string finalPath, string content)
        {
            return SidecarFileCommitBatch.StageWrite(p => File.WriteAllText(p, content), finalPath);
        }

        private static void Apply(params SidecarFileCommitBatch.StagedChange[] changes)
        {
            SidecarFileCommitBatch.Apply(new List<SidecarFileCommitBatch.StagedChange>(changes), () => false);
        }

        /// <summary>The first <paramref name="holds"/> attempts at any rename fail as a held file does.</summary>
        private static Func<int> HoldFor(int holds, int code = SharingViolation)
        {
            int calls = 0;
            SidecarFileCommitBatch.BeforeFileOperationForTesting = (op, s, d, b) =>
            {
                calls++;
                if (calls <= holds)
                    throw new IOException("held by another program", code);
            };
            return () => calls;
        }

        // ------------------------------------------------------------------ writes

        // A lock that clears within the limit is invisible: the write lands, two waits, one line.
        [Theory]
        [InlineData(SharingViolation)]
        [InlineData(unchecked((int)0x80070021))] // lock violation
        public void WriteHeldBriefly_SucceedsAfterWaiting(int code)
        {
            string head = Head("a.prec", "old");
            HoldFor(2, code);

            Apply(StageText(head, "new"));

            Assert.Equal("new", File.ReadAllText(head));
            Assert.Equal(2, waits);
            Assert.Contains(logLines, l => l.Contains("[RecordingStore]")
                && l.Contains("held by another program; ReplaceHead succeeded on attempt 3"));
            Assert.Empty(Directory.GetFiles(dir, "*.stage.*"));
        }

        // ReplaceFile's 1175 and 1176 leave both files under their own names: waited for too.
        [Theory]
        [InlineData(unchecked((int)0x80070497))] // 1175 ERROR_UNABLE_TO_REMOVE_REPLACED
        [InlineData(unchecked((int)0x80070498))] // 1176 ERROR_UNABLE_TO_MOVE_REPLACEMENT
        public void ReplaceFailsWithNamesIntact_IsRetried(int code)
        {
            string head = Head("a.prec", "old");
            HoldFor(1, code);

            Apply(StageText(head, "new"));

            Assert.Equal("new", File.ReadAllText(head));
            Assert.Equal(1, waits);
        }

        // A lock that outlasts the budget stops at the TOTAL cap of the save, counted through
        // the injected wait: three recordings' writes share ten waits, not ten each.
        [Fact]
        public void WriteHeldForever_StopsAtTheSaveWideCap()
        {
            HoldFor(int.MaxValue);
            int failures = 0;
            using (new TestScope("save"))
            {
                for (int i = 0; i < 3; i++)
                {
                    string head = Head("r" + i + ".prec", "old");
                    try { Apply(StageText(head, "new")); }
                    catch (IOException ex) when (SidecarLockRetry.IsSharingOrLockViolation(ex)) { failures++; }
                    Assert.Equal("old", File.ReadAllText(head));
                }
            }

            Assert.Equal(3, failures);
            Assert.Equal(SidecarLockRetry.BudgetMs / SidecarLockRetry.RetryWaitMs, waits);
            Assert.Contains(logLines, l => l.Contains("Sidecar file still held by another program at the wait cap"));
            Assert.Contains(logLines, l => l.Contains("Sidecar lock wait summary: scope=save")
                && l.Contains("waits=10") && l.Contains("capReached=true"));
        }

        // Outside a scope one batch has a budget of its own.
        [Fact]
        public void WriteHeldForever_OutsideAScope_StopsAtTheBatchCap()
        {
            HoldFor(int.MaxValue);
            string head = Head("a.prec", "old");
            Assert.Throws<IOException>(() => Apply(StageText(head, "new")));
            Assert.Equal(SidecarLockRetry.BudgetMs / SidecarLockRetry.RetryWaitMs, waits);
            Assert.Equal("old", File.ReadAllText(head));
        }

        // A failure that is not a lock is not retried.
        [Theory]
        [InlineData(unchecked((int)0x80070070))] // disk full
        [InlineData(unchecked((int)0x8007001F))] // general failure
        public void WriteFailsWithoutALock_IsNotRetried(int code)
        {
            string head = Head("a.prec", "old");
            Func<int> calls = HoldFor(int.MaxValue, code);

            Assert.Throws<IOException>(() => Apply(StageText(head, "new")));

            Assert.Equal(0, waits);
            Assert.Equal(1, calls());
            Assert.Equal("old", File.ReadAllText(head));
        }

        // ReplaceFile's 1177: the head already sits under the backup name. Not retried, and the
        // rollback puts it back under its own name, though the change never reached "committed".
        [Fact]
        public void ReplaceFailsAfterMovingTheHeadAside_RollbackPutsItBack()
        {
            string head = Head("a.prec", "old");
            SidecarFileCommitBatch.BeforeFileOperationForTesting = (op, source, destination, backup) =>
            {
                if (op != SidecarFileCommitBatch.FileOperation.ReplaceHead)
                    return;
                File.Move(destination, backup);
                throw new IOException("unable to move replacement 2", unchecked((int)0x80070499));
            };

            Assert.Throws<IOException>(() => Apply(StageText(head, "new")));

            Assert.Equal(0, waits);
            Assert.Equal("old", File.ReadAllText(head));
            Assert.Single(Directory.GetFiles(dir));
            Assert.Contains(logLines, l => l.Contains("Sidecar replace failed after the head moved to its backup name"));
        }

        // A swap that fails partway leaves the old files in place under their own names.
        [Fact]
        public void SwapFailsPartway_OldFilesStayUnderTheirNames()
        {
            string first = Head("a.prec", "old-a");
            string second = Head("a_vessel.craft", "old-b");
            SidecarFileCommitBatch.BeforeFileOperationForTesting = (op, source, destination, backup) =>
            {
                if (string.Equals(destination, second, StringComparison.Ordinal))
                    throw new IOException("injected", unchecked((int)0x8007001F));
            };

            Assert.Throws<IOException>(() => Apply(StageText(first, "new-a"), StageText(second, "new-b")));

            Assert.Equal("old-a", File.ReadAllText(first));
            Assert.Equal("old-b", File.ReadAllText(second));
            Assert.Equal(2, Directory.GetFiles(dir).Length);
        }

        // Pure: what counts as a hold a wait may cure.
        [Fact]
        public void IsRetryableHold_Table()
        {
            var replace = SidecarFileCommitBatch.FileOperation.ReplaceHead;
            var move = SidecarFileCommitBatch.FileOperation.MoveStagedToHead;
            Assert.True(SidecarFileCommitBatch.IsRetryableHold(new IOException("x", SharingViolation), move));
            Assert.True(SidecarFileCommitBatch.IsRetryableHold(new IOException("x", unchecked((int)0x80070497)), replace));
            Assert.True(SidecarFileCommitBatch.IsRetryableHold(new IOException("x", unchecked((int)0x80070498)), replace));
            Assert.False(SidecarFileCommitBatch.IsRetryableHold(new IOException("x", unchecked((int)0x80070497)), move));
            Assert.False(SidecarFileCommitBatch.IsRetryableHold(new IOException("x", unchecked((int)0x80070499)), replace));
            Assert.False(SidecarFileCommitBatch.IsRetryableHold(new IOException("x", unchecked((int)0x80070070)), replace));
            Assert.False(SidecarFileCommitBatch.IsRetryableHold(null, replace));
        }

        // Windows only (CI's mono emulates sharing in-process and behaves differently): a real
        // FileShare.None handle on the head, released at the first wait.
        [Fact]
        public void RealLock_OnTheHead_IsWaitedFor_WindowsOnly()
        {
            if (!IsWindows)
                return;
            string head = Head("a.prec", "old");
            SidecarFileCommitBatch.StagedChange change = StageText(head, "new");
            FileStream holder = new FileStream(head, FileMode.Open, FileAccess.Read, FileShare.None);
            SidecarLockRetry.WaitForTesting = ms =>
            {
                waits++;
                holder?.Dispose();
                holder = null;
            };
            try
            {
                Apply(change);
            }
            finally
            {
                holder?.Dispose();
            }

            Assert.Equal("new", File.ReadAllText(head));
            Assert.True(waits >= 1, "the real lock was waited for");
        }

        // ------------------------------------------------------------------ reads

        private Recording WrittenRecording(string id)
        {
            Recording rec = UnwritableFlightMemberTests.Rec(id, "Probe", 31u, "tree_read");
            Assert.True(RecordingSidecarStore.SaveRecordingFiles(rec));
            var loaded = new Recording
            {
                RecordingId = id,
                RecordingFormatVersion = rec.RecordingFormatVersion,
                RecordingSchemaGeneration = rec.RecordingSchemaGeneration,
                SidecarEpoch = rec.SidecarEpoch,
                PrecHash = rec.PrecHash,
            };
            return loaded;
        }

        // A file held at the load is read again once the hold clears. The trajectory reader
        // reports a garbled read as "invalid bytes", so the retry checks the file itself is held.
        [Fact]
        public void ReadHeldBriefly_IsReadAfterWaiting()
        {
            Recording rec = WrittenRecording("rec_read");
            string path = UnwritableFlightMemberTests.TrajectoryPath("rec_read");
            byte[] good = File.ReadAllBytes(path);
            File.WriteAllBytes(path, new byte[] { 1, 2, 3 });
            bool held = true;
            SidecarLockRetry.HeldByAnotherProgramForTesting = p => held && p == path;
            SidecarLockRetry.WaitForTesting = ms =>
            {
                waits++;
                File.WriteAllBytes(path, good);
                held = false;
            };

            Assert.True(RecordingSidecarStore.LoadRecordingFiles(rec));

            Assert.Equal(1, waits);
            Assert.Equal(4, rec.Points.Count);
            Assert.False(rec.SidecarLoadFailed);
            Assert.Contains(logLines, l => l.Contains("sidecar was held by another program; read on attempt 2"));
        }

        // A bad file that no program holds is not waited for.
        [Fact]
        public void ReadFailsWithoutAHold_IsNotRetried()
        {
            Recording rec = WrittenRecording("rec_read");
            string path = UnwritableFlightMemberTests.TrajectoryPath("rec_read");
            File.WriteAllBytes(path, new byte[] { 1, 2, 3 });
            SidecarLockRetry.HeldByAnotherProgramForTesting = p => false;

            Assert.False(RecordingSidecarStore.LoadRecordingFiles(rec));

            Assert.Equal(0, waits);
            Assert.Equal("magic-mismatch", rec.SidecarLoadFailureReason);
        }

        // A hold that outlasts the budget stops at the load-wide cap.
        [Fact]
        public void ReadHeldForever_StopsAtTheLoadWideCap()
        {
            Recording a = WrittenRecording("rec_a");
            Recording b = WrittenRecording("rec_b");
            File.WriteAllBytes(UnwritableFlightMemberTests.TrajectoryPath("rec_a"), new byte[] { 1, 2, 3 });
            File.WriteAllBytes(UnwritableFlightMemberTests.TrajectoryPath("rec_b"), new byte[] { 1, 2, 3 });
            SidecarLockRetry.HeldByAnotherProgramForTesting = p => true;

            using (new TestScope("load"))
            {
                Assert.False(RecordingSidecarStore.LoadRecordingFiles(a));
                Assert.False(RecordingSidecarStore.LoadRecordingFiles(b));
            }

            Assert.Equal(SidecarLockRetry.BudgetMs / SidecarLockRetry.RetryWaitMs, waits);
            Assert.Contains(logLines, l => l.Contains("LoadRecordingFiles: sidecar still held by another program at the wait cap"));
        }

        // Schema and missing-file failures are never waited for, held or not.
        [Fact]
        public void ReadFailsForAMissingFile_IsNotRetried()
        {
            var rec = new Recording
            {
                RecordingId = "rec_none",
                RecordingFormatVersion = RecordingStore.CurrentRecordingFormatVersion,
                RecordingSchemaGeneration = RecordingStore.CurrentRecordingSchemaGeneration,
            };
            SidecarLockRetry.HeldByAnotherProgramForTesting = p => true;

            Assert.False(RecordingSidecarStore.LoadRecordingFiles(rec));

            Assert.Equal(0, waits);
            Assert.Equal("trajectory-missing", rec.SidecarLoadFailureReason);
        }

        // Windows only: a real FileShare.None handle on the trajectory, released at the first
        // wait, seen through the real probe although the reader swallows the refused open.
        [Fact]
        public void RealLock_OnTheTrajectory_IsSeenAndWaitedFor_WindowsOnly()
        {
            if (!IsWindows)
                return;
            Recording rec = WrittenRecording("rec_read");
            string path = UnwritableFlightMemberTests.TrajectoryPath("rec_read");
            FileStream holder = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            SidecarLockRetry.WaitForTesting = ms =>
            {
                waits++;
                holder?.Dispose();
                holder = null;
            };
            try
            {
                Assert.True(RecordingSidecarStore.LoadRecordingFiles(rec));
            }
            finally
            {
                holder?.Dispose();
            }

            Assert.Equal(1, waits);
            Assert.Equal(4, rec.Points.Count);
        }

        // Pure: the failure reasons a restore keeps and a read waits for.
        [Theory]
        [InlineData("exception:IOException", true)]
        [InlineData("trajectory-invalid", true)]
        [InlineData("magic-mismatch", true)]
        [InlineData("stale-sidecar-epoch", true)]
        [InlineData("snapshot-vessel-invalid", true)]
        [InlineData("snapshot-ghost-invalid", true)]
        [InlineData("trajectory-missing", false)]
        [InlineData("trajectory-id-mismatch", false)]
        [InlineData("generation-mismatch", false)]
        [InlineData("format-version-mismatch", false)]
        [InlineData("snapshot-vessel-unsupported", false)]
        [InlineData(null, false)]
        public void IsUnreadableSidecarFailureReason_Table(string reason, bool expected)
        {
            Assert.Equal(expected, RecordingSidecarStore.IsUnreadableSidecarFailureReason(reason));
        }
    }
}
