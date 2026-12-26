using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

namespace Parsek
{
    /// <summary>
    /// Shared file I/O utilities for safe-write operations.
    /// </summary>
    internal static class FileIOUtils
    {
        /// <summary>
        /// Extension of the sidecar metadata file that <c>GamePersistence.SaveGame</c>
        /// writes next to every <c>.sfs</c> in the saves root (load-dialog metadata:
        /// UT, funds, science, reputation, thumbnail hash, etc.).
        /// </summary>
        internal const string LoadMetaExtension = ".loadmeta";

        /// <summary>
        /// Deletes the orphaned <c>.loadmeta</c> sidecar that <c>GamePersistence.SaveGame</c>
        /// leaves in the saves root after Parsek moves the matching <c>.sfs</c> into a Parsek
        /// subdirectory (<c>Parsek/Saves</c>, <c>Parsek/RewindPoints</c>). KSP's
        /// <c>SaveGame</c> always writes the <c>.sfs</c> + <c>.loadmeta</c> pair to the root;
        /// Parsek's quicksaves are loaded programmatically (the <c>.sfs</c> is copied back to
        /// the root first), so the root <c>.loadmeta</c> serves no purpose and only litters the
        /// save folder and the stock load dialog. Best-effort: a missing sidecar is a no-op and
        /// a delete failure is logged and swallowed (the orphan is harmless).
        /// </summary>
        /// <param name="savesDir">Absolute path to the save folder where SaveGame wrote.</param>
        /// <param name="saveBaseName">The save base name passed to SaveGame (no extension).</param>
        /// <param name="tag">Subsystem tag for log lines.</param>
        internal static void DeleteSaveSidecarLoadMeta(string savesDir, string saveBaseName, string tag)
        {
            if (string.IsNullOrEmpty(savesDir) || string.IsNullOrEmpty(saveBaseName))
                return;

            string loadMetaPath = Path.Combine(savesDir, saveBaseName + LoadMetaExtension);
            try
            {
                if (File.Exists(loadMetaPath))
                {
                    File.Delete(loadMetaPath);
                    ParsekLog.Verbose(tag,
                        $"Deleted orphaned save sidecar '{saveBaseName}{LoadMetaExtension}'");
                }
            }
            catch (Exception ex)
            {
                ParsekLog.Warn(tag,
                    $"Failed to delete orphaned save sidecar '{saveBaseName}{LoadMetaExtension}': {ex.Message}");
            }
        }

        /// <summary>
        /// Suffix of the sibling temp file both safe-write entry points serialize into before the
        /// swap (<c>&lt;path&gt;.tmp</c>). One constant for the producer and both sweepers: the
        /// recordings sweep (<c>RecordingFileJanitor.IsTransientSidecarArtifactFile</c>) and
        /// <see cref="SweepStaleSafeWriteTemp"/> for the fixed-path stores.
        /// </summary>
        internal const string SafeWriteTempSuffix = ".tmp";

        /// <summary>
        /// Deletes the stale <c>&lt;path&gt;.tmp</c> that a crash between the temp write and the
        /// swap of <see cref="SafeWriteConfigNode"/> / <see cref="SafeWriteBytes"/> leaves next to
        /// <paramref name="path"/>, when <paramref name="path"/> itself exists. Called from a
        /// store's LOAD path before it reads <paramref name="path"/>; returns true when a file
        /// was deleted.
        ///
        /// <para>
        /// Safe because a safe-write is synchronous on the main thread and Parsek starts no
        /// threads (<c>grep-audit-background-threads.ps1</c>): when a load runs, no write of the
        /// same file can be in flight, so any <c>.tmp</c> on disk is residue from a process that
        /// died mid-write. When <paramref name="path"/> exists, the crash hit before the swap
        /// (or <c>File.Replace</c> swapped atomically), so the real file holds the previous or
        /// the new bytes, the load reads it, and the <c>.tmp</c> is junk.
        /// </para>
        /// <para>
        /// <b>Real file missing after an interrupted move-aside swap: the previous file is
        /// restored</b> (todo SAFE-WRITE-FALLBACK-CRASH-LEAVES-FILE-MISSING). The fallback in
        /// <see cref="ReplaceDestination"/> moves the destination to <c>.bak.&lt;guid&gt;</c> and
        /// then the temp file into place; a crash between those two renames leaves no real file,
        /// the previous bytes in exactly one <c>.bak.&lt;guid&gt;</c> and the newest bytes in the
        /// <c>.tmp</c>. With that shape the <c>.bak.&lt;guid&gt;</c> (the last complete file) is
        /// moved back to the real name and a non-empty <c>.tmp</c> is kept aside, never deleted,
        /// as <c>&lt;path&gt;.interrupted-tmp.&lt;guid&gt;</c> (<see cref="InterruptedTempAsideInfix"/>,
        /// no longer a <c>.tmp</c> the sweeps act on); an empty <c>.tmp</c> holds nothing and is
        /// deleted. The <c>.tmp</c> is not promoted because it cannot be proven complete: a second
        /// crash mid-write before this sweep ran (the ledger's file sweep is skipped when the
        /// save's own node is read) leaves a partial <c>.tmp</c> beside the same old backup. The
        /// stores this sweep serves are mirrors and settings, so losing the newest bytes is
        /// harmless while reading a torn file is not. With no <c>.tmp</c> at all and exactly one
        /// <c>.bak.&lt;guid&gt;</c> (the fallback's own restore failed), the
        /// <c>.bak.&lt;guid&gt;</c> is moved back too.
        /// </para>
        /// <para>
        /// <b>Real file missing otherwise: the <c>.tmp</c> is KEPT.</b> A first-ever save
        /// interrupted mid-write leaves no real file, no <c>.bak.&lt;guid&gt;</c> and possibly a
        /// PARTIAL <c>.tmp</c>, which must not be read as data; with two or more
        /// <c>.bak.&lt;guid&gt;</c> siblings which one is the previous file is unknown. The
        /// <c>.tmp</c> is then neither deleted nor promoted: a Warn names it, its size and its
        /// <c>.bak.*</c> siblings so it can be recovered by hand. Fail-open: an IO error is logged
        /// and swallowed.
        /// </para>
        /// </summary>
        internal static bool SweepStaleSafeWriteTemp(string path, string tag)
        {
            if (string.IsNullOrEmpty(path))
                return false;
            return SweepOneStaleTemp(path + SafeWriteTempSuffix, path, tag) == StaleTempOutcome.Deleted;
        }

        internal enum StaleTempOutcome { Absent, Deleted, KeptRealMissing, Failed, RestoredFromBackup }

        /// <summary>
        /// Infix of the name an interrupted swap's <c>.tmp</c> is kept aside under when its
        /// <c>.bak.&lt;guid&gt;</c> is restored (<c>&lt;path&gt;.interrupted-tmp.&lt;guid&gt;</c>):
        /// not a <c>.tmp</c> and not a <c>.bak.&lt;guid&gt;</c>, so no sweep acts on it again.
        /// </summary>
        internal const string InterruptedTempAsideInfix = ".interrupted-tmp.";

        private static StaleTempOutcome SweepOneStaleTemp(string tmpPath, string path, string tag)
        {
            try
            {
                if (!File.Exists(tmpPath))
                {
                    // No temp: only the fallback's failed restore leaves the previous bytes
                    // alone under .bak.<guid> with no real file.
                    if (File.Exists(path))
                        return StaleTempOutcome.Absent;
                    string lone = FindSingleSwapBackup(path);
                    if (lone == null)
                        return StaleTempOutcome.Absent;
                    File.Move(lone, path);
                    ParsekLog.Warn(tag,
                        $"SafeWrite: restored missing '{path}' from the swap backup '{Path.GetFileName(lone)}' " +
                        "left by an interrupted save (no temp file)");
                    return StaleTempOutcome.RestoredFromBackup;
                }
                long bytes = new FileInfo(tmpPath).Length;
                if (!File.Exists(path))
                {
                    string bak = FindSingleSwapBackup(path);
                    if (bak != null)
                    {
                        // The temp moves first: if the backup's move then fails, the next
                        // sweep finds the lone backup with no temp and restores it.
                        string aside = null;
                        if (bytes > 0)
                        {
                            aside = path + InterruptedTempAsideInfix + Guid.NewGuid().ToString("N");
                            File.Move(tmpPath, aside);
                        }
                        else
                        {
                            File.Delete(tmpPath);
                        }
                        File.Move(bak, path);
                        ParsekLog.Warn(tag,
                            $"SafeWrite: restored missing '{path}' from the swap backup '{Path.GetFileName(bak)}' " +
                            "(the last complete file) left by an interrupted save; " +
                            (aside != null
                                ? $"the interrupted save's temp file ({bytes.ToString(CultureInfo.InvariantCulture)} bytes, " +
                                  $"possibly partial) is kept aside as '{Path.GetFileName(aside)}'"
                                : "the interrupted save's temp file was empty and was deleted"));
                        return StaleTempOutcome.RestoredFromBackup;
                    }
                    ParsekLog.Warn(tag,
                        $"SafeWrite: kept stale temp file '{tmpPath}' ({bytes.ToString(CultureInfo.InvariantCulture)} bytes) " +
                        $"because its real file '{path}' is missing; it may hold the newest save " +
                        "(interrupted swap) or a partial first save, recover by hand if needed; " +
                        $"bakSiblings={DescribeBakSiblings(path)}");
                    return StaleTempOutcome.KeptRealMissing;
                }
                File.Delete(tmpPath);
                ParsekLog.Info(tag,
                    $"SafeWrite: deleted stale temp file '{tmpPath}' ({bytes.ToString(CultureInfo.InvariantCulture)} bytes, " +
                    $"left by an interrupted save); '{Path.GetFileName(path)}' untouched");
                return StaleTempOutcome.Deleted;
            }
            catch (Exception ex)
            {
                ParsekLog.Warn(tag,
                    $"SafeWrite: failed to sweep stale temp file '{tmpPath}' " +
                    $"({ex.GetType().Name}: {ex.Message}); left in place");
                return StaleTempOutcome.Failed;
            }
        }

        /// <summary>
        /// The one <c>&lt;path&gt;.bak.&lt;32 hex&gt;</c> sibling the swap fallback leaves, or null
        /// when there is none or more than one (then which is the previous file is unknown).
        /// </summary>
        internal static string FindSingleSwapBackup(string path)
        {
            string dir = Path.GetDirectoryName(path);
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir))
                return null;
            string prefix = Path.GetFileName(path) + SwapBackupExtensionPrefix;
            string[] candidates = Directory.GetFiles(dir, prefix + "*", SearchOption.TopDirectoryOnly);
            string found = null;
            for (int i = 0; i < candidates.Length; i++)
            {
                string name = Path.GetFileName(candidates[i]);
                if (!IsSwapBackupName(name, prefix))
                    continue;
                if (found != null)
                    return null;
                found = candidates[i];
            }
            return found;
        }

        /// <summary>Pure: <paramref name="name"/> is <paramref name="prefix"/> plus a
        /// <c>Guid.ToString("N")</c> (32 hex digits), the only names the fallback writes.</summary>
        internal static bool IsSwapBackupName(string name, string prefix)
        {
            if (name == null || prefix == null || !name.StartsWith(prefix, StringComparison.Ordinal))
                return false;
            string tail = name.Substring(prefix.Length);
            if (tail.Length != 32)
                return false;
            for (int i = 0; i < tail.Length; i++)
            {
                char c = tail[i];
                bool hex = (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F');
                if (!hex)
                    return false;
            }
            return true;
        }

        /// <summary>Lists the swap fallback's <c>&lt;path&gt;.bak.*</c> siblings for a log line;
        /// never throws.</summary>
        private static string DescribeBakSiblings(string path)
        {
            try
            {
                string dir = Path.GetDirectoryName(path);
                if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir))
                    return "none";
                string[] baks = Directory.GetFiles(dir,
                    Path.GetFileName(path) + SwapBackupExtensionPrefix + "*", SearchOption.TopDirectoryOnly);
                if (baks.Length == 0)
                    return "none";
                var names = new string[baks.Length];
                for (int i = 0; i < baks.Length; i++)
                    names[i] = Path.GetFileName(baks[i]);
                Array.Sort(names, StringComparer.Ordinal);
                return string.Join(",", names);
            }
            catch (Exception ex)
            {
                return "unknown(" + ex.GetType().Name + ")";
            }
        }

        /// <summary>
        /// Directory form of <see cref="SweepStaleSafeWriteTemp"/> for stores whose file names
        /// vary (the per-UT <c>baseline_*.pgsb</c>): sweeps every <c>&lt;file&gt;.tmp</c> in
        /// <paramref name="dir"/> whose stem matches <paramref name="fileSearchPattern"/> (a
        /// pattern for the REAL file, e.g. <c>baseline_*.pgsb</c>), applying the same per-file
        /// rule (deleted when the real file exists, kept with a Warn when it is missing).
        /// Non-recursive. Unlike the fixed-path stores, these names never repeat, so without a
        /// sweep the residue would accumulate. Returns the count deleted; logs one summary line.
        /// </summary>
        internal static int SweepStaleSafeWriteTemps(string dir, string fileSearchPattern, string tag)
        {
            if (string.IsNullOrEmpty(dir) || string.IsNullOrEmpty(fileSearchPattern))
                return 0;

            string[] candidates;
            try
            {
                if (!Directory.Exists(dir))
                    return 0;
                candidates = Directory.GetFiles(dir, fileSearchPattern + SafeWriteTempSuffix,
                    SearchOption.TopDirectoryOnly);
            }
            catch (Exception ex)
            {
                ParsekLog.Warn(tag,
                    $"SafeWrite: failed to list stale temp files in '{dir}' " +
                    $"({ex.GetType().Name}: {ex.Message}); left in place");
                return 0;
            }

            int deleted = 0;
            int kept = 0;
            int failed = 0;
            int restored = 0;
            for (int i = 0; i < candidates.Length; i++)
            {
                // Windows GetFiles matches a 3-char extension as a prefix ("*.tmp" also
                // returns "x.tmpx"), so re-check the exact suffix before touching anything.
                string tmpPath = candidates[i];
                if (!tmpPath.EndsWith(SafeWriteTempSuffix, StringComparison.OrdinalIgnoreCase))
                    continue;
                string realPath = tmpPath.Substring(0, tmpPath.Length - SafeWriteTempSuffix.Length);
                switch (SweepOneStaleTemp(tmpPath, realPath, tag))
                {
                    case StaleTempOutcome.Deleted: deleted++; break;
                    case StaleTempOutcome.KeptRealMissing: kept++; break;
                    case StaleTempOutcome.Failed: failed++; break;
                    case StaleTempOutcome.RestoredFromBackup: restored++; break;
                }
            }

            if (deleted > 0 || kept > 0 || failed > 0 || restored > 0)
                ParsekLog.Info(tag,
                    $"SafeWrite: swept stale temp files in '{dir}' pattern={fileSearchPattern}{SafeWriteTempSuffix} " +
                    $"deleted={deleted.ToString(CultureInfo.InvariantCulture)} " +
                    $"keptRealMissing={kept.ToString(CultureInfo.InvariantCulture)} " +
                    $"failed={failed.ToString(CultureInfo.InvariantCulture)} " +
                    $"restored={restored.ToString(CultureInfo.InvariantCulture)}");
            return deleted;
        }

        /// <summary>
        /// Suffix PREFIX of the transient copy the swap fallback parks the previous destination
        /// under while the replacement is moved into place; a fresh GUID is appended so the name
        /// can never collide with a real file a user or another mod owns (a bare
        /// <c>persistent.sfs.bak</c> would). Same convention as
        /// <see cref="SidecarFileCommitBatch"/>, which also makes crash residue sweepable:
        /// <c>RecordingStore.OrphanCleanup.IsTransientSidecarArtifactFile</c> matches
        /// <c>&lt;suffix&gt;.bak.</c> with the trailing dot. The copy only exists between the two
        /// moves of <see cref="ReplaceDestination"/> and is deleted on success.
        /// </summary>
        internal const string SwapBackupExtensionPrefix = ".bak.";

        /// <summary>
        /// TEST SEAM ONLY - always <c>false</c> in the game. When set, <see cref="ReplaceDestination"/>
        /// skips <see cref="File.Replace(string,string,string,bool)"/> and takes the move-aside
        /// fallback, which is otherwise unreachable from a unit test: on a healthy local filesystem
        /// <c>File.Replace</c> always succeeds, so the fallback's success / restore paths would
        /// carry no coverage at all. Tests must reset it in their Dispose. It is fenced only by
        /// the <c>Sequential</c> xUnit collection, not by any lock; a concurrent reader outside
        /// that collection would nonetheless be benign, since the fallback is result-equivalent
        /// to <c>File.Replace</c> - it just reaches the same end state by a different route.
        /// </summary>
        internal static bool ForceMoveAsideFallbackForTesting;

        /// <summary>
        /// Writes a ConfigNode to disk using the safe-write pattern: serialize to a sibling
        /// <c>.tmp</c>, verify the temp file really landed, then swap it onto the destination.
        /// Ensures the parent directory exists. Logs and throws on failure.
        ///
        /// <para>
        /// <b>Ordering invariant - the previous file is never the thing that gets lost.</b>
        /// <c>ConfigNode.Save</c> reports failure through its <c>bool</c> return and swallows
        /// its own IO exception (disk full, permission denied, destination locked), so that
        /// return value is checked here: a failed serialize deletes the temp file and throws
        /// WITHOUT touching the destination, leaving the caller's previous data intact.
        /// Ignoring it used to be destructive - the old delete-then-move sequence deleted the
        /// destination and then failed to move a temp file that was never written, destroying
        /// the caller's data with nothing to show for it. The swap itself is atomic on the
        /// <c>File.Replace</c> path and narrowed to a rename-pair (with the previous file kept
        /// under a named <c>.bak.&lt;guid&gt;</c>) on the fallback; see
        /// <see cref="ReplaceDestination"/>.
        /// </para>
        /// <para>
        /// <b>Durability before the swap.</b> A rename can reach the disk before the data it
        /// names, so a power loss right after the swap could leave the destination zero-filled
        /// or torn while a save already names its new hash. The temp file is therefore flushed
        /// to the device (<see cref="TryFlushFileToDisk"/>) before the swap; the same holds for
        /// <see cref="SafeWriteBytes(byte[],string,string)"/>, for every staged sidecar write
        /// (the staged file is written through these two) and for <see cref="SafeMove"/>.
        /// </para>
        /// </summary>
        internal static void SafeWriteConfigNode(ConfigNode node, string path, string tag)
        {
            if (node == null) throw new ArgumentNullException(nameof(node));
            if (string.IsNullOrEmpty(path)) throw new ArgumentException("path is required", nameof(path));

            string dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
            {
                Directory.CreateDirectory(dir);
            }

            string tmpPath = path + SafeWriteTempSuffix;
            DestState destBefore = crashAfterTempPattern != null ? ProbeDest(path) : default(DestState);

            bool saved;
            try
            {
                saved = node.Save(tmpPath);
            }
            catch (Exception ex)
            {
                TryDeleteScratch(tmpPath, tag);
                ParsekLog.Warn(tag,
                    $"SafeWrite: failed to write temp file '{tmpPath}' " +
                    $"(ConfigNode.Save threw {ex.GetType().Name}: {ex.Message}) - " +
                    $"destination '{path}' left untouched");
                throw;
            }

            // Belt and braces: a Save that reports success but wrote nothing is treated as a
            // failure too. An empty node legitimately serializes to a zero-byte file, so the
            // size check only applies when the node actually carries content.
            bool nodeHasContent = node.values.Count > 0 || node.nodes.Count > 0;
            var tmpInfo = new FileInfo(tmpPath);
            if (!saved || !tmpInfo.Exists || (nodeHasContent && tmpInfo.Length == 0))
            {
                string reason = !saved
                    ? "ConfigNode.Save returned false"
                    : (!tmpInfo.Exists ? "temp file missing after save" : "temp file empty after save");
                TryDeleteScratch(tmpPath, tag);
                ParsekLog.Warn(tag,
                    $"SafeWrite: failed to write temp file '{tmpPath}' ({reason}) - " +
                    $"destination '{path}' left untouched");
                throw new IOException(
                    $"Failed to write ConfigNode temp file '{tmpPath}' ({reason}); " +
                    $"'{path}' was left untouched");
            }

            // ConfigNode.Save opens, writes and closes the file itself: reopen the temp to make
            // its bytes durable before the swap can make the new name durable.
            TryFlushFileToDisk(tmpPath, tag);
            MaybeInjectCrashAfterTemp(tmpPath, path, destBefore);
            ReplaceOrDiscardTemp(tmpPath, path, tag);
        }

        /// <summary>Attempts <see cref="SaveConfigNodeInPlace"/> makes before the lock is an error.</summary>
        internal const int InPlaceSaveMaxAttempts = 10;

        /// <summary>Wait between two attempts of <see cref="SaveConfigNodeInPlace"/>.</summary>
        internal const int InPlaceSaveRetryMs = 25;

        /// <summary>
        /// Rewrites a save file that was itself written a moment ago (the rewind and Re-Fly temp
        /// copies in the saves root). <c>ConfigNode.Save</c> opens its file with
        /// <c>FileShare.None</c>, so any reader another program has on the fresh copy (a virus
        /// scanner, an indexer, a backup tool) fails the open with a sharing violation, usually
        /// for about 10 ms. Only that failure is retried, and every attempt writes the whole file
        /// (on Windows a refused open leaves the file as it was; Mono on Linux has already emptied
        /// it). Every other exception, and a lock that outlives the attempts, is thrown unchanged.
        /// Blocks the calling thread for at most
        /// (<see cref="InPlaceSaveMaxAttempts"/> - 1) * <see cref="InPlaceSaveRetryMs"/> ms.
        /// </summary>
        internal static void SaveConfigNodeInPlace(
            ConfigNode node, string path, string tag, Action<int> wait = null)
        {
            if (node == null) throw new ArgumentNullException(nameof(node));

            for (int attempt = 1; ; attempt++)
            {
                try
                {
                    node.Save(path);
                    if (attempt > 1)
                        ParsekLog.Info(tag,
                            $"Save file was locked by another program, written on attempt {attempt}: '{path}'");
                    return;
                }
                catch (IOException ex) when (IsSharingViolation(ex) && attempt < InPlaceSaveMaxAttempts)
                {
                    (wait ?? System.Threading.Thread.Sleep)(InPlaceSaveRetryMs);
                }
            }
        }

        /// <summary>
        /// True for ERROR_SHARING_VIOLATION (32) and ERROR_LOCK_VIOLATION (33), which .NET and
        /// mono both carry in the low word of the exception's HResult.
        /// </summary>
        internal static bool IsSharingViolation(IOException ex)
        {
            int code = ex == null ? 0 : ex.HResult & 0xFFFF;
            return code == 32 || code == 33;
        }

        /// <summary>
        /// One pass's budget for waiting out files another program holds: every step gets up to
        /// <see cref="InPlaceSaveMaxAttempts"/> tries, <see cref="InPlaceSaveRetryMs"/> ms apart, and
        /// the whole pass at most <see cref="MaxWaits"/> waits (about 2 s), so a folder full of held
        /// files cannot freeze the game.
        /// </summary>
        internal sealed class HeldFileBudget
        {
            internal const int MaxWaits = 80;
            internal int WaitsLeft = MaxWaits;
        }

        /// <summary>
        /// Runs one file step again while another program holds the file (<see cref="IsHeldFile"/>);
        /// every other exception, and a hold that outlives the tries or the budget, is thrown
        /// unchanged. The step is told whether this is its last try. Blocks the calling thread.
        /// </summary>
        internal static void RetryWhileHeld(Action<bool> step, HeldFileBudget budget)
        {
            for (int attempt = 1; ; attempt++)
            {
                bool last = attempt >= InPlaceSaveMaxAttempts || budget.WaitsLeft <= 0;
                try
                {
                    step(last);
                    return;
                }
                catch (Exception ex) when (!last && IsHeldFile(ex))
                {
                    budget.WaitsLeft--;
                    System.Threading.Thread.Sleep(InPlaceSaveRetryMs);
                }
            }
        }

        /// <summary>
        /// Whether a file can be overwritten in place, waiting out another program's short hold
        /// (<see cref="RetryWhileHeld"/>, at most about a quarter of a second). Opens it with the
        /// access and sharing <c>ConfigNode.Save</c> uses, but writes nothing and does not
        /// truncate it. False only while the file is held to the end (<see cref="IsHeldFile"/>);
        /// a missing file, or one that fails for another reason, is left to the write to judge.
        /// </summary>
        internal static bool WaitUntilWritable(string path, string tag)
        {
            if (string.IsNullOrEmpty(path) || !File.Exists(path))
                return true;
            int tries = 0;
            try
            {
                RetryWhileHeld(last =>
                {
                    tries++;
                    using (File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) { }
                }, new HeldFileBudget());
            }
            catch (Exception ex)
            {
                bool held = IsHeldFile(ex);
                ParsekLog.Warn(tag,
                    $"Save file cannot be opened for writing after {tries} tries (held={held}): " +
                    $"'{path}' {ex.GetType().Name}: {ex.Message}");
                return !held;
            }
            if (tries > 1)
                ParsekLog.Info(tag, $"Save file was locked by another program, free on attempt {tries}: '{path}'");
            return true;
        }

        /// <summary>A sharing or lock violation, or a refused access (what a file being deleted by
        /// another program, or a read-only one, gives; .NET's folder rename gives it as an
        /// <see cref="IOException"/> with ERROR_ACCESS_DENIED).</summary>
        internal static bool IsHeldFile(Exception ex)
        {
            return ex is UnauthorizedAccessException || IsSharingViolation(ex as IOException)
                || (ex is IOException && (ex.HResult & 0xFFFF) == 5);
        }

        /// <summary>Clears a file's read-only attribute, as stock does before it deletes a save's
        /// files (<c>MainMenu.DeleteDirectory</c>). A missing file is a no-op.</summary>
        internal static void ClearReadOnly(string path)
        {
            if (!File.Exists(path))
                return;
            FileAttributes attributes = File.GetAttributes(path);
            if ((attributes & FileAttributes.ReadOnly) != 0)
                File.SetAttributes(path, attributes & ~FileAttributes.ReadOnly);
        }

        /// <summary>
        /// TEST SEAM ONLY - null in the game. Called with the path after each successful
        /// <see cref="TryFlushFileToDisk"/>, so a test can see which files were made durable and
        /// in what order relative to the swap. Tests must reset it in their Dispose.
        /// </summary>
        internal static Action<string> FlushedToDiskForTesting;

        /// <summary>
        /// Makes the bytes already written to <paramref name="path"/> durable (the OS write cache
        /// flushed to the device: <c>FlushFileBuffers</c> on Windows, <c>fsync</c> on mono), so
        /// a power loss after a later rename cannot leave the renamed file pointing at unwritten
        /// (zero-filled or torn) data. Opens the existing file for writing without truncating
        /// and writes nothing. Fail-open: a filesystem that refuses the flush keeps today's
        /// behavior, with one rate-limited Warn on <paramref name="tag"/> (no per-file line).
        /// Returns true when the flush ran.
        /// </summary>
        internal static bool TryFlushFileToDisk(string path, string tag)
        {
            if (string.IsNullOrEmpty(path))
                return false;
            try
            {
                using (var fs = new FileStream(path, FileMode.Open, FileAccess.Write, FileShare.ReadWrite))
                    fs.Flush(true);
                FlushedToDiskForTesting?.Invoke(path);
                return true;
            }
            catch (Exception ex)
            {
                ParsekLog.WarnRateLimited(tag, "safewrite-flush-failed",
                    $"SafeWrite: could not flush '{path}' to disk ({ex.GetType().Name}: {ex.Message}); " +
                    "the write goes ahead without the durability flush");
                return false;
            }
        }

        /// <summary>
        /// Writes raw bytes to disk using the same safe-write pattern as ConfigNode files:
        /// write to a sibling <c>.tmp</c>, then swap it onto the destination. Same ordering
        /// invariant as <see cref="SafeWriteConfigNode"/> - a failed temp write leaves the
        /// destination untouched, and the swap never loses the previous bytes.
        /// <see cref="File.WriteAllBytes"/> throws rather than returning a status, so its
        /// exception is re-thrown verbatim (callers that inspect the exception type keep the
        /// behaviour they had) after the partial temp file is cleaned up.
        /// </summary>
        internal static void SafeWriteBytes(byte[] data, string path, string tag)
        {
            SafeWriteBytes(data, path, tag, flushToDisk: true);
        }

        /// <summary>
        /// <see cref="SafeWriteBytes(byte[],string,string)"/> with the durability flush made
        /// optional: <paramref name="flushToDisk"/> false is for a regenerable cache (the
        /// <c>.pann</c> annotations, recomputed whenever they fail to read), whose many writes
        /// during a cold load are not worth one device flush each.
        /// </summary>
        internal static void SafeWriteBytes(byte[] data, string path, string tag, bool flushToDisk)
        {
            SafeWriteBytes(data, data?.Length ?? 0, path, tag, flushToDisk);
        }

        /// <summary>The same for the first <paramref name="count"/> bytes of a buffer that is
        /// longer than its content.</summary>
        internal static void SafeWriteBytes(byte[] data, int count, string path, string tag, bool flushToDisk)
        {
            if (string.IsNullOrEmpty(path)) throw new ArgumentException("path is required", nameof(path));

            string dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
            {
                Directory.CreateDirectory(dir);
            }

            string tmpPath = path + SafeWriteTempSuffix;
            DestState destBefore = crashAfterTempPattern != null ? ProbeDest(path) : default(DestState);
            byte[] bytes = data ?? Array.Empty<byte>();
            FileStream stream = null;
            try
            {
                // File.WriteAllBytes, kept open so the same handle flushes the bytes to the
                // device before the swap (the flush itself is fail-open, see TryFlushFileToDisk).
                stream = new FileStream(tmpPath, FileMode.Create, FileAccess.Write, FileShare.Read);
                stream.Write(bytes, 0, count);
                if (flushToDisk)
                {
                    stream.Flush(false);
                    try
                    {
                        stream.Flush(true);
                        FlushedToDiskForTesting?.Invoke(tmpPath);
                    }
                    catch (Exception flushEx)
                    {
                        ParsekLog.WarnRateLimited(tag, "safewrite-flush-failed",
                            $"SafeWrite: could not flush '{tmpPath}' to disk ({flushEx.GetType().Name}: " +
                            $"{flushEx.Message}); the write goes ahead without the durability flush");
                    }
                }
                stream.Dispose();
                stream = null;
            }
            catch (Exception ex)
            {
                try { stream?.Dispose(); } catch { }
                TryDeleteScratch(tmpPath, tag);
                ParsekLog.Warn(tag,
                    $"SafeWrite: failed to write temp file '{tmpPath}' " +
                    $"({ex.GetType().Name}: {ex.Message}) - destination '{path}' left untouched");
                throw;
            }

            MaybeInjectCrashAfterTemp(tmpPath, path, destBefore);
            ReplaceOrDiscardTemp(tmpPath, path, tag);
        }

        // ----- Crash-after-temp fault hook (automation only; D16 `safe-write`) -----

        /// <summary>
        /// The exception the crash-after-temp hook throws. A dedicated type so the one
        /// in-process cleanup that would otherwise erase a real crash's residue
        /// (<c>SidecarFileCommitBatch.StageWrite</c>'s staged-file delete) can let it pass:
        /// a process that dies runs no catch block, so the orphan <c>.tmp</c> must survive
        /// for the next load to sweep. Never thrown unless the seam armed the hook.
        /// </summary>
        internal sealed class SafeWriteInjectedCrashException : IOException
        {
            internal SafeWriteInjectedCrashException(string message) : base(message) { }
        }

        internal struct DestState
        {
            internal bool Exists;
            internal long Length;
            internal long WriteTicks;
        }

        /// <summary>Path substring the armed hook fires on; null = disarmed (every player build).</summary>
        private static string crashAfterTempPattern;

        /// <summary>How many times the hook has fired this process (read by the seam probe).</summary>
        internal static int CrashAfterTempFiredCount { get; private set; }

        internal static bool IsCrashAfterTempArmed => crashAfterTempPattern != null;

        /// <summary>
        /// Arms the one-shot crash-after-temp hook for the next safe-write whose destination
        /// path contains <paramref name="pathPattern"/>. Refused unless
        /// <paramref name="seamArmed"/> is true: the only production caller is the
        /// <c>SafeWriteCrash</c> seam verb, which passes the command addon's own arm flag
        /// (<c>PARSEK_TEST_COMMANDS=1</c>, read once at Awake), so no player build can arm it.
        /// </summary>
        internal static bool ArmCrashAfterTemp(string pathPattern, bool seamArmed)
        {
            if (!seamArmed || string.IsNullOrEmpty(pathPattern))
            {
                ParsekLog.Warn("SafeWrite",
                    $"crash-after-temp arm refused seamArmed={seamArmed} " +
                    $"pattern={(string.IsNullOrEmpty(pathPattern) ? "<empty>" : pathPattern)}");
                return false;
            }
            crashAfterTempPattern = pathPattern;
            ParsekLog.Info("SafeWrite", $"crash-after-temp armed pattern={pathPattern} phase=after-temp");
            return true;
        }

        /// <summary>Disarms the hook and zeroes the fire count (test teardown).</summary>
        internal static void ResetCrashAfterTempForTesting()
        {
            crashAfterTempPattern = null;
            CrashAfterTempFiredCount = 0;
        }

        /// <summary>Pure fire predicate: armed, and the destination path contains the pattern.</summary>
        internal static bool ShouldCrashAfterTemp(string armedPattern, string path)
        {
            return !string.IsNullOrEmpty(armedPattern) && !string.IsNullOrEmpty(path)
                && path.IndexOf(armedPattern, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        /// <summary>Pure: the destination is untouched when its existence, length and write
        /// time all equal what they were when the safe-write started.</summary>
        internal static bool IsDestUntouched(DestState before, DestState now)
        {
            return before.Exists == now.Exists && before.Length == now.Length
                && before.WriteTicks == now.WriteTicks;
        }

        internal static DestState ProbeDest(string path)
        {
            var info = new FileInfo(path);
            return info.Exists
                ? new DestState { Exists = true, Length = info.Length, WriteTicks = info.LastWriteTimeUtc.Ticks }
                : default(DestState);
        }

        private static void MaybeInjectCrashAfterTemp(string tmpPath, string path, DestState destBefore)
        {
            string pattern = crashAfterTempPattern;
            if (!ShouldCrashAfterTemp(pattern, path))
                return;

            // One-shot: disarm BEFORE the throw, so the product's own retry / next save
            // writes normally.
            crashAfterTempPattern = null;
            CrashAfterTempFiredCount++;
            DestState destNow = ProbeDest(path);
            long tmpBytes = File.Exists(tmpPath) ? new FileInfo(tmpPath).Length : -1;
            ParsekLog.Info("SafeWrite",
                $"crash-after-temp fired phase=after-temp path='{path}' tmp='{tmpPath}' " +
                $"tmpBytes={tmpBytes} destExists={destNow.Exists} " +
                $"destUntouched={IsDestUntouched(destBefore, destNow)} pattern={pattern}");
            throw new SafeWriteInjectedCrashException(
                $"Injected crash after temp write '{tmpPath}' (pattern '{pattern}'); '{path}' not swapped");
        }

        /// <summary>
        /// Swaps a written temp file onto its destination for the two safe-write entry points.
        /// A failed swap leaves the previous file recoverable (see
        /// <see cref="ReplaceDestination"/>'s ordering notes - in the double-failure corner that
        /// means the previous bytes sit at the logged <c>.bak.&lt;guid&gt;</c> rather than at the
        /// destination), so the temp file is discarded rather than orphaned next to the real
        /// file, and the failure is logged before it re-throws.
        /// </summary>
        private static void ReplaceOrDiscardTemp(string tmpPath, string path, string tag)
        {
            try
            {
                ReplaceDestination(tmpPath, path, tag);
            }
            catch (Exception ex)
            {
                TryDeleteScratch(tmpPath, tag);
                ParsekLog.Warn(tag,
                    $"SafeWrite: failed to replace '{path}' with temp file '{tmpPath}' " +
                    $"({ex.GetType().Name}: {ex.Message}); the temp file was discarded");
                throw;
            }
        }

        /// <summary>
        /// Moves <paramref name="src"/> onto <paramref name="dst"/>, overwriting an existing
        /// destination. Ensures the destination directory exists, then swaps through
        /// <see cref="ReplaceDestination"/> so an existing destination is replaced rather than
        /// deleted-then-rewritten. Logs and re-throws on failure; the caller decides how to
        /// recover.
        ///
        /// <para>
        /// Used by <see cref="RewindPointAuthor"/> to move the stock KSP save from the
        /// saves root (where <c>GamePersistence.SaveGame</c> writes) to the RP subdir
        /// <c>Parsek/RewindPoints/&lt;rpId&gt;.sfs</c> (design §5.10). Stock writes that file
        /// without a device flush, so the source is flushed first
        /// (<see cref="TryFlushFileToDisk"/>, fail-open): a power loss after the move then cannot
        /// leave the rewind point's quicksave zero-filled under its final name.
        /// </para>
        /// </summary>
        internal static void SafeMove(string src, string dst, string tag)
        {
            if (string.IsNullOrEmpty(src)) throw new ArgumentException("src is required", nameof(src));
            if (string.IsNullOrEmpty(dst)) throw new ArgumentException("dst is required", nameof(dst));

            string dstDir = Path.GetDirectoryName(dst);
            if (!string.IsNullOrEmpty(dstDir) && !Directory.Exists(dstDir))
            {
                Directory.CreateDirectory(dstDir);
            }

            if (File.Exists(dst))
            {
                ParsekLog.Verbose(tag,
                    $"SafeMove: overwriting existing destination '{dst}'");
            }

            if (File.Exists(src))
                TryFlushFileToDisk(src, tag);

            try
            {
                ReplaceDestination(src, dst, tag);
                ParsekLog.Verbose(tag,
                    $"SafeMove: moved '{src}' -> '{dst}'");
            }
            catch (Exception ex)
            {
                ParsekLog.Warn(tag,
                    $"SafeMove: replace('{src}' -> '{dst}') failed: {ex.GetType().Name}: {ex.Message}");
                throw;
            }
        }

        /// <summary>
        /// Puts <paramref name="sourcePath"/>'s content at <paramref name="destPath"/>
        /// (consuming the source, as <see cref="File.Move"/> does) without the destination ever
        /// becoming unrecoverable.
        ///
        /// <para>
        /// <b>Ordering invariant - the previous file is never the thing that gets lost:</b>
        /// </para>
        /// <list type="number">
        /// <item>Missing source: throws before anything at all is touched. A caller handing us
        /// a source that was never produced is an input error, not a reason to disturb the
        /// destination.</item>
        /// <item>No destination yet: a bare <see cref="File.Move"/> is atomic on the same
        /// volume, and there is nothing to lose if it fails. It never overwrites on .NET
        /// Framework, so if something else wins the race for that name in the TOCTOU window
        /// the move throws instead of clobbering it - loud, which is the safe outcome.</item>
        /// <item>Destination exists: <see cref="File.Replace(string,string,string,bool)"/> swaps
        /// it in one call - the destination holds either the old or the new content at every
        /// instant, never neither. <c>ignoreMetadataErrors: true</c> matches
        /// <see cref="SidecarFileCommitBatch"/>: the strict form fails on ACL / metadata
        /// mismatches (cloud-synced folders, non-NTFS volumes) and would push routine writes
        /// onto the weaker fallback. Mono's implementation is not dependable on every
        /// filesystem, so a throw here is not fatal; it falls through to (4).</item>
        /// <item>Fallback: the original is MOVED ASIDE to a uniquely-named sibling
        /// <c>.bak.&lt;guid&gt;</c> (never deleted, never a name anything else could own), the
        /// replacement is moved into place, and only then is the aside copy removed. If the
        /// second move fails, the aside copy is moved back; if even that fails, the previous
        /// file is still on disk under its <c>.bak.&lt;guid&gt;</c> name and the log says so.
        /// This path is NOT atomic - between the two renames the destination is briefly absent -
        /// but the window is a rename-pair rather than a write, the previous bytes always survive
        /// somewhere named in the log, and a store's load-side sweep
        /// (<see cref="SweepStaleSafeWriteTemp"/>) puts the real file back after a crash in that
        /// window.</item>
        /// </list>
        /// </summary>
        private static void ReplaceDestination(string sourcePath, string destPath, string tag)
        {
            if (!File.Exists(sourcePath))
            {
                throw new FileNotFoundException(
                    $"Safe-write source '{sourcePath}' does not exist; " +
                    $"'{destPath}' was left untouched", sourcePath);
            }

            if (!File.Exists(destPath))
            {
                // Nothing to preserve. File.Move never overwrites on .NET Framework, so a
                // racing creation in this window throws rather than being clobbered.
                File.Move(sourcePath, destPath);
                return;
            }

            if (!ForceMoveAsideFallbackForTesting)
            {
                try
                {
                    File.Replace(sourcePath, destPath, null, true);
                    return;
                }
                catch (Exception ex)
                {
                    // ReplaceFile can fail AFTER the replacement has already landed
                    // (ERROR_UNABLE_TO_MOVE_REPLACEMENT_2). If the source is gone and the
                    // destination is there, the new content IS in place and rolling back
                    // through the fallback would be the destructive act.
                    if (!File.Exists(sourcePath) && File.Exists(destPath))
                    {
                        ParsekLog.Warn(tag,
                            $"SafeReplace: File.Replace('{sourcePath}' -> '{destPath}') reported " +
                            $"{ex.GetType().Name}: {ex.Message}, but the replacement is already " +
                            "in place - treating as success");
                        return;
                    }

                    ParsekLog.Verbose(tag,
                        $"SafeReplace: File.Replace('{sourcePath}' -> '{destPath}') unavailable " +
                        $"({ex.GetType().Name}: {ex.Message}); using the move-aside fallback");
                }
            }

            // GUID-suffixed so this can never be a file a user or another mod owns (a bare
            // "<name>.bak" would be), and so no pre-delete is needed to claim the name.
            string bakPath = destPath + SwapBackupExtensionPrefix + Guid.NewGuid().ToString("N");

            File.Move(destPath, bakPath);
            try
            {
                File.Move(sourcePath, destPath);
            }
            catch (Exception ex)
            {
                ParsekLog.Warn(tag,
                    $"SafeReplace: failed to move '{sourcePath}' onto '{destPath}' " +
                    $"({ex.GetType().Name}: {ex.Message}) - restoring the original from '{bakPath}'");
                try
                {
                    File.Move(bakPath, destPath);
                }
                catch (Exception restoreEx)
                {
                    ParsekLog.Warn(tag,
                        $"SafeReplace: failed to restore the original '{destPath}' from '{bakPath}' " +
                        $"({restoreEx.GetType().Name}: {restoreEx.Message}) - the previous file is " +
                        $"still on disk as '{bakPath}' and can be renamed back by hand");
                }
                throw;
            }

            TryDeleteScratch(bakPath, tag);
        }

        /// <summary>
        /// Best-effort delete of a scratch file (a <c>.tmp</c> that never made it, or the
        /// transient <c>.bak</c> after a successful swap). Never throws: the caller is either
        /// already unwinding a failure or has already committed the real write.
        /// </summary>
        private static void TryDeleteScratch(string path, string tag)
        {
            try
            {
                if (File.Exists(path))
                    File.Delete(path);
            }
            catch (Exception ex)
            {
                ParsekLog.Warn(tag,
                    $"Failed to delete scratch file '{path}': {ex.Message}");
            }
        }

        /// <summary>
        /// Recursively copies the directory tree at <paramref name="src"/> into
        /// <paramref name="dst"/>, returning the number of files and total bytes copied.
        /// Top-level subdirectories whose name is in <paramref name="excludeTopLevelDirs"/>
        /// (case-insensitive; pass a <see cref="StringComparer.OrdinalIgnoreCase"/> set) are
        /// skipped; the exclusion applies only at the first level. A non-existent source is a
        /// no-op success. Unlike <see cref="SafeMove"/>/<see cref="SafeWriteConfigNode"/> (which
        /// re-throw), this returns <c>false</c> on any failure so the caller can stage-and-abort;
        /// per-file logging is intentionally omitted (batch-counting convention) - the caller
        /// logs the aggregate <c>files=N bytes=M</c> summary.
        /// </summary>
        internal static bool CopyDirectory(
            string src, string dst, ISet<string> excludeTopLevelDirs, string tag,
            out int filesCopied, out long bytesCopied)
        {
            filesCopied = 0;
            bytesCopied = 0;
            try
            {
                var di = new DirectoryInfo(src);
                if (!di.Exists)
                {
                    ParsekLog.Verbose(tag, $"CopyDirectory: source '{src}' does not exist — skipped");
                    return true;
                }

                Directory.CreateDirectory(dst);

                foreach (FileInfo f in di.GetFiles())
                {
                    f.CopyTo(Path.Combine(dst, f.Name), false);
                    filesCopied++;
                    bytesCopied += f.Length;
                }

                foreach (DirectoryInfo sub in di.GetDirectories())
                {
                    if (excludeTopLevelDirs != null && excludeTopLevelDirs.Contains(sub.Name))
                        continue;
                    // Exclusion applies only at the top level: recurse with a null exclude set.
                    if (!CopyDirectory(sub.FullName, Path.Combine(dst, sub.Name), null, tag,
                            out int f2, out long b2))
                        return false;
                    filesCopied += f2;
                    bytesCopied += b2;
                }

                return true;
            }
            catch (Exception ex)
            {
                ParsekLog.Warn(tag,
                    $"CopyDirectory('{src}' -> '{dst}') failed: {ex.GetType().Name}:{ex.Message}");
                return false;
            }
        }
    }
}
