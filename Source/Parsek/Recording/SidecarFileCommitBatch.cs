using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

namespace Parsek
{
    internal static class SidecarFileCommitBatch
    {
        internal static Action<string> DeleteTransientArtifactOverrideForTesting;

        /// <summary>The three renames a batch makes.</summary>
        internal enum FileOperation
        {
            /// <summary><c>File.Replace(staged, head, backup)</c>: a write over an existing head.</summary>
            ReplaceHead,
            /// <summary><c>File.Move(staged, head)</c>: a write where no head exists.</summary>
            MoveStagedToHead,
            /// <summary><c>File.Move(head, backup)</c>: a delete.</summary>
            MoveHeadAside,
        }

        /// <summary>
        /// TEST SEAM ONLY - null in the game. Called with (operation, source, destination,
        /// backup) just before each rename; an exception it throws is that rename's failure (a
        /// hook may also move files first, to leave the state a partial failure leaves). Lets
        /// the tests make a rename fail the way a locked file fails on Windows, also under mono.
        /// </summary>
        internal static Action<FileOperation, string, string, string> BeforeFileOperationForTesting;

        internal sealed class StagedChange
        {
            public string FinalPath;
            public string StagedPath;
            public bool DeleteExisting;

            // Retention (design-load-restores-the-save.md 4.4): for a hashed sidecar kind the
            // replaced or deleted head is backed up under _versions and filed there by the
            // hash of its own bytes after the batch commits, instead of being deleted.
            public SidecarKind RetainKind;
            public string RetainRecordingId;

            // Hash of the staged bytes (the new head). Computed by Apply for a retained write
            // when the caller did not supply it; read back by the caller after Apply.
            public string StagedHash;

            internal bool IsRetained =>
                RetainKind != SidecarKind.None && !string.IsNullOrEmpty(RetainRecordingId);
        }

        private const string Tag = "RecordingStore";

        // Process-lifetime retention counters behind the rate-limited summary line.
        private static int retainedFiled;
        private static int retainedIdenticalExists;
        private static int retainedSameAsHead;
        private static int retainedLeftIncoming;

        private sealed class CommittedChange
        {
            public StagedChange Change;
            public bool HadOriginalFile;
            public bool Committed;
            public string BackupPath;
        }

        internal static StagedChange StageWrite(Action<string> writer, string finalPath)
        {
            if (writer == null)
                throw new ArgumentNullException(nameof(writer));
            if (string.IsNullOrEmpty(finalPath))
                throw new ArgumentException("Final path is required.", nameof(finalPath));

            string dir = Path.GetDirectoryName(finalPath);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                Directory.CreateDirectory(dir);

            string stagedPath = finalPath + ".stage." + Guid.NewGuid().ToString("N");
            try
            {
                writer(stagedPath);
            }
            // The automation-only crash-after-temp hook stands in for a process death, which
            // runs no catch block: its residue must reach the next load's orphan sweep.
            catch (Exception ex) when (!(ex is FileIOUtils.SafeWriteInjectedCrashException))
            {
                DeleteTransientArtifact(stagedPath);
                DeleteTransientArtifact(stagedPath + FileIOUtils.SafeWriteTempSuffix);
                throw;
            }

            return new StagedChange
            {
                FinalPath = finalPath,
                StagedPath = stagedPath,
                DeleteExisting = false
            };
        }

        /// <summary>A staged write whose replaced head is retained as a version (design 4.4).</summary>
        internal static StagedChange StageRetainedWrite(
            Action<string> writer, string finalPath, string recordingId, SidecarKind kind)
        {
            StagedChange change = StageWrite(writer, finalPath);
            change.RetainKind = kind;
            change.RetainRecordingId = recordingId;
            return change;
        }

        /// <summary>A delete of a head whose bytes are retained as a version (design 4.4).</summary>
        internal static StagedChange RetainedDelete(string finalPath, string recordingId, SidecarKind kind)
        {
            return new StagedChange
            {
                FinalPath = finalPath,
                DeleteExisting = true,
                RetainKind = kind,
                RetainRecordingId = recordingId,
            };
        }

        /// <summary>
        /// Deletes one file whose bytes need no retention (a readable mirror, a <c>.pann</c>, a
        /// version just promoted to head) through a one-change batch. Returns false when the delete threw; the file is then still there.
        /// </summary>
        internal static bool TryDeleteUnretained(string path, Func<bool> suppressLogging, out string failure)
        {
            failure = null;
            if (string.IsNullOrEmpty(path) || !File.Exists(path))
                return true;
            try
            {
                Apply(new List<StagedChange>
                {
                    new StagedChange { FinalPath = path, DeleteExisting = true }
                }, suppressLogging);
                return true;
            }
            catch (Exception ex)
            {
                failure = ex.GetType().Name + ":" + ex.Message;
                return false;
            }
        }

        internal static void Apply(List<StagedChange> changes, Func<bool> suppressLogging)
        {
            if (changes == null || changes.Count == 0)
                return;

            var committed = new List<CommittedChange>(changes.Count);
            // Outside a save or load scope this batch has a lock-wait budget of its own.
            int lockWaitedMs = 0;
            try
            {
                for (int i = 0; i < changes.Count; i++)
                {
                    StagedChange change = changes[i];
                    var state = new CommittedChange
                    {
                        Change = change,
                        HadOriginalFile = !string.IsNullOrEmpty(change.FinalPath) && File.Exists(change.FinalPath),
                        BackupPath = BuildBackupPath(change)
                    };

                    if (change.IsRetained
                        && !change.DeleteExisting
                        && change.StagedHash == null
                        && !string.IsNullOrEmpty(change.StagedPath)
                        && File.Exists(change.StagedPath))
                    {
                        change.StagedHash = SidecarContentHash.ComputeFile(change.StagedPath);
                    }

                    // Listed before its rename: a replace that fails after moving the head to
                    // the backup name marks the state committed, and the rollback below then
                    // puts the head back. A state still uncommitted is skipped by the rollback.
                    committed.Add(state);

                    if (change.DeleteExisting)
                    {
                        if (state.HadOriginalFile)
                        {
                            RunWithLockRetry(FileOperation.MoveHeadAside,
                                change.FinalPath, state.BackupPath, null, state, ref lockWaitedMs, suppressLogging);
                            state.Committed = true;
                        }
                    }
                    else if (!string.IsNullOrEmpty(change.StagedPath))
                    {
                        if (state.HadOriginalFile)
                            RunWithLockRetry(FileOperation.ReplaceHead,
                                change.StagedPath, change.FinalPath, state.BackupPath, state, ref lockWaitedMs, suppressLogging);
                        else
                            RunWithLockRetry(FileOperation.MoveStagedToHead,
                                change.StagedPath, change.FinalPath, null, state, ref lockWaitedMs, suppressLogging);

                        state.Committed = true;
                    }
                }
            }
            catch
            {
                // #366: per-step try/catch so a rollback failure on one file
                // (e.g. backup deleted by external process or disk full mid-restore)
                // doesn't abort the remaining rollback. Atomicity is best-effort
                // across multiple files; the goal is to minimize remaining
                // inconsistency rather than achieve perfect rollback.
                for (int i = committed.Count - 1; i >= 0; i--)
                {
                    try
                    {
                        RestoreCommittedChange(committed[i]);
                    }
                    catch (Exception rollbackEx)
                    {
                        if (suppressLogging == null || !suppressLogging())
                        {
                            string finalPath = committed[i]?.Change?.FinalPath ?? "?";
                            ParsekLog.Warn("RecordingStore",
                                $"ApplyStagedSidecarChanges: rollback step failed " +
                                $"path={finalPath} " +
                                $"ex={rollbackEx.GetType().Name}:{rollbackEx.Message}");
                        }
                    }
                }
                throw;
            }
            finally
            {
                CleanupArtifacts(changes, committed: null, suppressLogging: suppressLogging);
            }

            CleanupCommittedBackups(committed, suppressLogging);
        }

        /// <summary>
        /// Runs one rename, waiting through a hold by another program within the save's or the
        /// load's shared budget (<see cref="SidecarLockRetry"/>). Retried only when the failure
        /// is a sharing or lock violation (or, for a replace, ReplaceFile's 1175 / 1176, after
        /// which Microsoft's documentation says both files keep their names) AND every file still
        /// has the name it had before the attempt. A replace that failed after the head was
        /// moved to the backup name (ReplaceFile's 1177, or any failure that leaves that state)
        /// marks <paramref name="state"/> committed, so the batch's rollback moves the head back.
        /// Every other failure is thrown at once.
        /// </summary>
        private static void RunWithLockRetry(
            FileOperation op, string source, string destination, string backup,
            CommittedChange state, ref int lockWaitedMs, Func<bool> suppressLogging)
        {
            for (int attempt = 1; ; attempt++)
            {
                try
                {
                    BeforeFileOperationForTesting?.Invoke(op, source, destination, backup);
                    switch (op)
                    {
                        case FileOperation.ReplaceHead:
                            File.Replace(source, destination, backup, true);
                            break;
                        default:
                            File.Move(source, destination);
                            break;
                    }
                    if (attempt > 1 && (suppressLogging == null || !suppressLogging()))
                    {
                        ParsekLog.Info(Tag,
                            $"Sidecar file was held by another program; {op} succeeded on attempt " +
                            $"{attempt.ToString(CultureInfo.InvariantCulture)}: path='{destination}'");
                    }
                    return;
                }
                catch (IOException ex) when (IsRetryableHold(ex, op) && NamesIntact(op, source, destination, backup))
                {
                    if (!SidecarLockRetry.TryWait(ref lockWaitedMs))
                    {
                        if (suppressLogging == null || !suppressLogging())
                        {
                            ParsekLog.Warn(Tag,
                                $"Sidecar file still held by another program at the wait cap: op={op} " +
                                $"path='{destination}' code={(ex.HResult & 0xFFFF).ToString(CultureInfo.InvariantCulture)} " +
                                $"attempts={attempt.ToString(CultureInfo.InvariantCulture)} " +
                                $"capMs={SidecarLockRetry.BudgetMs.ToString(CultureInfo.InvariantCulture)} - the write fails");
                        }
                        throw;
                    }
                }
                catch (IOException ex) when (op == FileOperation.ReplaceHead
                    && IsReplacedHeadUnderBackupName(destination, backup))
                {
                    state.Committed = true;
                    if (suppressLogging == null || !suppressLogging())
                    {
                        ParsekLog.Warn(Tag,
                            $"Sidecar replace failed after the head moved to its backup name: path='{destination}' " +
                            $"backup='{backup}' code={(ex.HResult & 0xFFFF).ToString(CultureInfo.InvariantCulture)} " +
                            "- the rollback moves it back");
                    }
                    throw;
                }
            }
        }

        /// <summary>
        /// A failure a wait may cure: a sharing or lock violation (32 / 33), or for a replace
        /// ReplaceFile's ERROR_UNABLE_TO_REMOVE_REPLACED (1175) and ERROR_UNABLE_TO_MOVE_REPLACEMENT
        /// (1176). Never 1177 (ERROR_UNABLE_TO_MOVE_REPLACEMENT_2), which leaves the head under the
        /// backup name.
        /// </summary>
        internal static bool IsRetryableHold(IOException ex, FileOperation op)
        {
            if (ex == null)
                return false;
            if (FileIOUtils.IsSharingViolation(ex))
                return true;
            int code = ex.HResult & 0xFFFF;
            return op == FileOperation.ReplaceHead && (code == 1175 || code == 1176);
        }

        /// <summary>True when every file of the rename still has its name from before the attempt.</summary>
        internal static bool NamesIntact(FileOperation op, string source, string destination, string backup)
        {
            if (string.IsNullOrEmpty(source) || string.IsNullOrEmpty(destination) || !File.Exists(source))
                return false;
            if (op == FileOperation.ReplaceHead)
                return File.Exists(destination) && (string.IsNullOrEmpty(backup) || !File.Exists(backup));
            return !File.Exists(destination);
        }

        /// <summary>A failed replace whose head is gone from its name and sits under the backup name.</summary>
        internal static bool IsReplacedHeadUnderBackupName(string destination, string backup)
        {
            return !string.IsNullOrEmpty(destination) && !string.IsNullOrEmpty(backup)
                && !File.Exists(destination) && File.Exists(backup);
        }

        internal static void CleanupStagedArtifacts(List<StagedChange> changes, Func<bool> suppressLogging)
        {
            CleanupArtifacts(changes, committed: null, suppressLogging: suppressLogging);
        }

        private static string BuildBackupPath(StagedChange change)
        {
            if (change == null || string.IsNullOrEmpty(change.FinalPath))
                return null;

            if (!change.IsRetained)
                return change.FinalPath + ".bak." + Guid.NewGuid().ToString("N");

            // Same directory tree as the head, so the replace stays a rename and a rollback
            // restores from it exactly as from a .bak.
            string versionsDir = SidecarVersions.VersionsDirectoryForHead(change.FinalPath);
            if (!Directory.Exists(versionsDir))
                Directory.CreateDirectory(versionsDir);
            return Path.Combine(versionsDir,
                SidecarVersions.IncomingFileName(change.RetainRecordingId, change.RetainKind));
        }

        private static void RestoreCommittedChange(CommittedChange state)
        {
            if (state == null || !state.Committed || state.Change == null || string.IsNullOrEmpty(state.Change.FinalPath))
                return;

            if (state.Change.DeleteExisting)
            {
                if (!state.HadOriginalFile || string.IsNullOrEmpty(state.BackupPath) || !File.Exists(state.BackupPath))
                    return;

                if (File.Exists(state.Change.FinalPath))
                    File.Delete(state.Change.FinalPath);

                File.Move(state.BackupPath, state.Change.FinalPath);
                return;
            }

            if (state.HadOriginalFile)
            {
                if (string.IsNullOrEmpty(state.BackupPath) || !File.Exists(state.BackupPath))
                    return;

                if (File.Exists(state.Change.FinalPath))
                    File.Replace(state.BackupPath, state.Change.FinalPath, null, true);
                else
                    File.Move(state.BackupPath, state.Change.FinalPath);
                return;
            }

            if (File.Exists(state.Change.FinalPath))
                File.Delete(state.Change.FinalPath);
        }

        private static void CleanupArtifacts(
            List<StagedChange> changes,
            List<CommittedChange> committed,
            Func<bool> suppressLogging)
        {
            var failures = new List<string>();

            if (changes != null)
            {
                for (int i = 0; i < changes.Count; i++)
                {
                    string stagedPath = changes[i]?.StagedPath;
                    RecordCleanupFailure(failures, DeleteTransientArtifact(stagedPath));
                    RecordCleanupFailure(
                        failures,
                        DeleteTransientArtifact(
                            string.IsNullOrEmpty(stagedPath) ? null : stagedPath + FileIOUtils.SafeWriteTempSuffix));
                }
            }

            if (committed != null)
            {
                for (int i = 0; i < committed.Count; i++)
                {
                    string backupPath = committed[i]?.BackupPath;
                    RecordCleanupFailure(failures, DeleteTransientArtifact(backupPath));
                }
            }

            if (failures.Count > 0 && (suppressLogging == null || !suppressLogging()))
            {
                ParsekLog.Warn("RecordingStore",
                    $"Sidecar transient cleanup failed: count={failures.Count} first={failures[0]}");
            }
        }

        private static void CleanupCommittedBackups(
            List<CommittedChange> committed,
            Func<bool> suppressLogging)
        {
            var unretained = new List<CommittedChange>(committed.Count);
            for (int i = 0; i < committed.Count; i++)
            {
                CommittedChange state = committed[i];
                if (state?.Change != null && state.Change.IsRetained)
                    FileRetainedBackup(state, suppressLogging);
                else
                    unretained.Add(state);
            }
            CleanupArtifacts(changes: null, committed: unretained, suppressLogging: suppressLogging);
        }

        /// <summary>
        /// Design 4.4 steps 2-4: hash the replaced head from its own bytes (never from
        /// memory's idea of it) and rename it to <c>_versions/&lt;id&gt;.&lt;hash&gt;&lt;suffix&gt;</c>.
        /// An existing target holds the same bytes and a hash equal to the new head's means a
        /// byte-identical rewrite: the incoming backup is dropped in both cases. A failure
        /// leaves the <c>.incoming.</c> file for the collector to file.
        /// </summary>
        private static void FileRetainedBackup(CommittedChange state, Func<bool> suppressLogging)
        {
            StagedChange change = state.Change;
            string backup = state.BackupPath;
            if (string.IsNullOrEmpty(backup) || !File.Exists(backup))
                return;

            string reason = change.DeleteExisting ? "delete" : "rewrite";
            string hash = null;
            string outcome;
            try
            {
                hash = SidecarContentHash.ComputeFile(backup);
                string target = Path.Combine(
                    Path.GetDirectoryName(backup),
                    SidecarVersions.VersionFileName(change.RetainRecordingId, hash, change.RetainKind));

                if (!change.DeleteExisting
                    && string.Equals(hash, change.StagedHash, StringComparison.Ordinal))
                {
                    outcome = DeleteTransientArtifact(backup) == null ? "same-as-head" : "left-incoming";
                }
                else if (File.Exists(target))
                {
                    outcome = DeleteTransientArtifact(backup) == null ? "identical-exists" : "left-incoming";
                }
                else
                {
                    File.Move(backup, target);
                    outcome = "filed";
                }
            }
            catch (Exception ex)
            {
                outcome = "left-incoming";
                if (suppressLogging == null || !suppressLogging())
                {
                    ParsekLog.Warn(Tag,
                        $"Sidecar retention filing failed: rec={change.RetainRecordingId} " +
                        $"kind={SidecarVersions.Label(change.RetainKind)} backup='{backup}' " +
                        $"ex={ex.GetType().Name}:{ex.Message} - left for the collector");
                }
            }

            switch (outcome)
            {
                case "filed": retainedFiled++; break;
                case "identical-exists": retainedIdenticalExists++; break;
                case "same-as-head": retainedSameAsHead++; break;
                default: retainedLeftIncoming++; break;
            }

            if (suppressLogging == null || !suppressLogging())
            {
                ParsekLog.Verbose(Tag,
                    $"Sidecar retained: rec={change.RetainRecordingId} " +
                    $"kind={SidecarVersions.Label(change.RetainKind)} hash={hash ?? "<unknown>"} " +
                    $"reason={reason} outcome={outcome}");
                ParsekLog.VerboseRateLimited(Tag, "sidecar-retention-summary",
                    $"Sidecar retention summary (process): filed={retainedFiled} " +
                    $"identicalExists={retainedIdenticalExists} sameAsHead={retainedSameAsHead} " +
                    $"leftIncoming={retainedLeftIncoming}", 30.0);
            }
        }

        private static void RecordCleanupFailure(List<string> failures, string failure)
        {
            if (failures == null || string.IsNullOrEmpty(failure))
                return;

            failures.Add(failure);
        }

        private static string DeleteTransientArtifact(string path)
        {
            if (string.IsNullOrEmpty(path) || !File.Exists(path))
                return null;

            try
            {
                if (DeleteTransientArtifactOverrideForTesting != null)
                    DeleteTransientArtifactOverrideForTesting(path);
                else
                    File.Delete(path);
                return null;
            }
            catch (Exception ex)
            {
                return $"path='{path}' ex={ex.GetType().Name}:{ex.Message}";
            }
        }
    }
}
