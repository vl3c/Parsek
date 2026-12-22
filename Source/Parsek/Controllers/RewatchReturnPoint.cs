using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;

namespace Parsek
{
    /// <summary>The return point's own copy misses a file or holds it at another size: it cannot put the folder back.</summary>
    internal sealed class RewatchCopyDamagedException : IOException
    {
        internal RewatchCopyDamagedException(string message) : base(message) { }
    }

    /// <summary>
    /// The return point (design-mission-rewatch.md 5.2, 6.2, 6.4): a byte copy of the save
    /// folder and a phased marker under <c>GameData/Parsek/PluginData/Rewatch/&lt;folder&gt;/</c>.
    /// The directory-level operations take absolute paths, so the unit tests drive them over
    /// temp folders; only the path roots read the game, and the entry save is passed in.
    /// </summary>
    internal static class RewatchReturnPoint
    {
        internal const string MarkerFileName = "rewatch-marker.cfg";
        internal const string CopyDirName = "copy";
        /// <summary>The sibling of the return points' root where a point the recovery gave up is kept (6.4); nothing reads it.</summary>
        internal const string KeptDirName = "RewatchKept";
        private static readonly CultureInfo ic = CultureInfo.InvariantCulture;

        /// <summary>Test seam: the directory that holds every return point (null = the game's).</summary>
        internal static string RootOverrideForTesting;

        // ------------------------------------------------------------------ paths (live)

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static string ReturnPointsRoot()
        {
            if (RootOverrideForTesting != null)
                return RootOverrideForTesting;
            return Path.Combine(Path.Combine(Path.Combine(Path.Combine(
                KSPUtil.ApplicationRootPath ?? "", "GameData"), "Parsek"), "PluginData"), "Rewatch");
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static string SaveDirFor(string folder)
        {
            return Path.Combine(Path.Combine(KSPUtil.ApplicationRootPath ?? "", "saves"), folder ?? "");
        }

        internal static string PointDirFor(string root, string folder)
        {
            return Path.Combine(root, folder ?? "");
        }

        /// <summary>
        /// The folder's return point has a marker, in place or still under a write's temp or
        /// backup name: a new visit may not start over it.
        /// </summary>
        internal static bool MarkerExists(string root, string folder)
        {
            string dir = PointDirFor(root, folder);
            return Directory.Exists(dir) && Directory.GetFiles(dir, MarkerFileName + "*").Length > 0;
        }

        /// <summary>
        /// A later start may still put the save back from this folder's return point: its marker is
        /// in phase Ready or Restoring and no recovery gave it up (6.4). An unreadable marker is no:
        /// the recovery keeps it and restores nothing from it.
        /// </summary>
        internal static bool WillBePutBack(string root, string folder, string saveDir)
        {
            RewatchMarker marker = string.IsNullOrEmpty(folder) ? null : ReadMarker(PointDirFor(root, folder));
            return marker != null
                && (marker.Phase == RewatchMarkerPhase.Ready || marker.Phase == RewatchMarkerPhase.Restoring)
                && !IsSkipped(saveDir, marker);
        }

        // ------------------------------------------------------------------ marker I/O

        internal static void WriteMarker(string pointDir, RewatchMarker marker)
        {
            Directory.CreateDirectory(pointDir);
            var root = new ConfigNode();
            root.AddNode(marker.ToNode());
            // The old marker must survive until the new one is in place: a point with no marker
            // is swept at the next start, and its copy may be the only one of the player's game.
            FileIOUtils.SafeWriteConfigNode(root, Path.Combine(pointDir, MarkerFileName), RewatchDecisions.Tag);
        }

        /// <summary>
        /// Puts back a marker file that a stopped write left missing (6.4), before anything
        /// decides by its absence. The swap's own backup is restored by the safe write's sweep.
        /// A lone temp file is what a build that deleted the marker before its move left: it is
        /// then complete, and it is taken when the point had reached the restore or was given
        /// up. Any other lone temp belongs to an entry the visit never followed, and is swept.
        /// Throws when a marker may be there but cannot be put back: the caller then keeps the
        /// point as it is.
        /// </summary>
        internal static void RecoverMarkerFile(string pointDir)
        {
            string path = Path.Combine(pointDir, MarkerFileName);
            if (File.Exists(path))
                return;
            FileIOUtils.SweepStaleSafeWriteTemp(path, RewatchDecisions.Tag);
            string tmp = path + FileIOUtils.SafeWriteTempSuffix;
            if (File.Exists(path))
                return;
            if (Directory.GetFiles(pointDir, MarkerFileName + FileIOUtils.SwapBackupExtensionPrefix + "*").Length > 0)
                throw new IOException("only the marker's swap backup is there");
            if (!File.Exists(tmp))
                return;
            RewatchMarker m = ReadMarkerFile(tmp);
            if (m == null && Directory.Exists(Path.Combine(pointDir, CopyDirName)))
                throw new IOException("the marker's temp file is unreadable beside a copy");
            if (m == null || (m.Phase != RewatchMarkerPhase.Restoring && m.Phase != RewatchMarkerPhase.Skipped))
                return;
            File.Move(tmp, path);
            ParsekLog.Warn(RewatchDecisions.Tag, "marker put back from an interrupted write dir="
                + Path.GetFileName(pointDir) + " phase=" + m.Phase);
        }

        internal static RewatchMarker ReadMarker(string pointDir)
        {
            return ReadMarkerFile(Path.Combine(pointDir, MarkerFileName));
        }

        private static RewatchMarker ReadMarkerFile(string path)
        {
            if (!File.Exists(path))
                return null;
            try
            {
                ConfigNode root = ConfigNode.Load(path);
                return RewatchMarker.FromNode(root);
            }
            catch (Exception ex)
            {
                ParsekLog.Warn(RewatchDecisions.Tag, "marker unreadable file=" + Path.GetFileName(Path.GetDirectoryName(path)) + "/" + MarkerFileName
                    + " " + ex.GetType().Name);
                return null;
            }
        }

        // ------------------------------------------------------------------ a final skip (6.4)

        /// <summary>The note in the save folder that stands for the marker's Skipped phase when the marker could not be written.</summary>
        internal static string SkipNotePath(string saveDir, long startedUtcTicks)
        {
            return Path.Combine(Path.Combine(saveDir, "Parsek"), "rewatch-skipped-" + startedUtcTicks.ToString(ic) + ".txt");
        }

        /// <summary>The recovery gave this return point up at some start: by its marker, or by the note in the save folder.</summary>
        internal static bool IsSkipped(string saveDir, RewatchMarker marker)
        {
            return marker != null && (marker.Phase == RewatchMarkerPhase.Skipped
                || File.Exists(SkipNotePath(saveDir, marker.StartedUtcTicks)));
        }

        /// <summary>
        /// Gives a return point up for good (6.4): no later start restores from it, whatever the
        /// folder holds then, and it is never deleted. The marker's phase is written first, then
        /// the whole directory is moved out of the return points' root under its own name, so
        /// the save can be rewatched again; a crash between the two leaves the phase, and the
        /// next start only moves. When the marker cannot be written a note in the save folder
        /// stands for it: going on playing needs that folder writable, so a save that can be
        /// played on can also record the skip. Returns the kept directory's name, or null while
        /// it is still in the root. Never throws.
        /// </summary>
        internal static string GiveUp(string saveDir, string pointDir, RewatchMarker marker, string reason)
        {
            string recorded = null;
            if (marker.Phase == RewatchMarkerPhase.Skipped)
                recorded = "marker";
            else
            {
                RewatchMarkerPhase was = marker.Phase;
                try
                {
                    marker.Phase = RewatchMarkerPhase.Skipped;
                    WriteMarker(pointDir, marker);
                    recorded = "marker";
                }
                catch (Exception ex)
                {
                    marker.Phase = was;
                    ParsekLog.Warn(RewatchDecisions.Tag, "recovery: the skip could not be written to the marker folder="
                        + Path.GetFileName(pointDir) + " " + ex.GetType().Name + ": " + ex.Message);
                    recorded = WriteSkipNote(saveDir, marker.StartedUtcTicks) ? "note" : null;
                }
            }
            string kept = MoveToKept(pointDir, marker.StartedUtcTicks);
            string line = "recovery: skip is final folder=" + Path.GetFileName(pointDir) + " reason=" + reason
                + " recorded=" + (recorded ?? "none") + " keptAs=" + (kept ?? "-");
            if (recorded == null && kept == null)
                ParsekLog.Warn(RewatchDecisions.Tag, line + ": nothing could be written; the next start judges the folder again");
            else
                ParsekLog.Info(RewatchDecisions.Tag, line);
            return kept;
        }

        private static bool WriteSkipNote(string saveDir, long startedUtcTicks)
        {
            try
            {
                string path = SkipNotePath(saveDir, startedUtcTicks);
                if (!File.Exists(path))
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(path));
                    File.WriteAllText(path, "recoverySkipped startedUtcTicks=" + startedUtcTicks.ToString(ic));
                }
                return true;
            }
            catch (Exception ex)
            {
                ParsekLog.Warn(RewatchDecisions.Tag, "recovery: the skip note could not be written "
                    + ex.GetType().Name + ": " + ex.Message);
                return false;
            }
        }

        /// <summary>The kept directory's name: the save folder's and the visit's start (UTC).</summary>
        internal static string KeptNameFor(string folder, long startedUtcTicks)
        {
            long t = Math.Max(DateTime.MinValue.Ticks, Math.Min(DateTime.MaxValue.Ticks, startedUtcTicks));
            return folder + "-" + new DateTime(t, DateTimeKind.Utc).ToString("yyyyMMdd-HHmmss", ic);
        }

        // One rename on the same volume, so the point is whole in one place or the other.
        private static string MoveToKept(string pointDir, long startedUtcTicks)
        {
            try
            {
                string full = Path.GetFullPath(pointDir).TrimEnd('\\', '/');
                string keptRoot = Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(full)), KeptDirName);
                Directory.CreateDirectory(keptRoot);
                string name = KeptNameFor(Path.GetFileName(full), startedUtcTicks);
                string target = name;
                for (int n = 2; Directory.Exists(Path.Combine(keptRoot, target)) || File.Exists(Path.Combine(keptRoot, target)); n++)
                    target = name + "-" + n.ToString(ic);
                Directory.Move(full, Path.Combine(keptRoot, target));
                return target;
            }
            catch (Exception ex)
            {
                ParsekLog.Warn(RewatchDecisions.Tag, "recovery: the skipped return point could not be moved aside dir="
                    + Path.GetFileName(pointDir) + " " + ex.GetType().Name + ": " + ex.Message + "; the next start tries again");
                return null;
            }
        }

        // ------------------------------------------------------------------ listing / hashing

        /// <summary>
        /// Every file under <paramref name="saveDir"/>, relative with forward slashes; files under
        /// <c>Backup/</c> are listed by name and size only. With <paramref name="hash"/> the other
        /// files carry their SHA-1.
        /// </summary>
        internal static List<RewatchFileEntry> ListFolder(string saveDir, bool hash)
        {
            var list = new List<RewatchFileEntry>();
            if (!Directory.Exists(saveDir))
                return list;
            string full = Path.GetFullPath(saveDir).TrimEnd('\\', '/');
            string[] files = Directory.GetFiles(full, "*", SearchOption.AllDirectories);
            Array.Sort(files, StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < files.Length; i++)
            {
                string rel = files[i].Substring(full.Length).TrimStart('\\', '/').Replace('\\', '/');
                var fi = new FileInfo(files[i]);
                bool backup = RewatchMarker.IsBackupPath(rel);
                list.Add(new RewatchFileEntry
                {
                    Path = rel,
                    Size = fi.Length,
                    Sha1 = backup || !hash ? null : Sha1Of(files[i]),
                    IsBackupName = backup,
                    MTimeUtcTicks = fi.LastWriteTimeUtc.Ticks,
                });
            }
            return list;
        }

        internal static string Sha1Of(string path)
        {
            using (var sha = System.Security.Cryptography.SHA1.Create())
            using (FileStream fs = File.OpenRead(path))
                return RewatchMarker.ToHex(sha.ComputeHash(fs));
        }

        private const int CompareBufferBytes = 1 << 16;

        // The recovery's wait for a file another program holds (6.4): per file, and for the
        // whole pass, so a folder full of locked files holds the main menu under a second.
        private const int UnreadableAttemptsPerFile = 4;
        private const int UnreadableRetriesPerPass = 12;
        private const int UnreadableRetryMs = 60;

        /// <summary>
        /// The two files hold the same bytes (same length, then every byte compared). A plain
        /// read and compare, far cheaper than a hash under Mono's managed SHA-1 (11.19).
        /// </summary>
        internal static bool FilesEqual(string a, string b)
        {
            using (var fa = new FileStream(a, FileMode.Open, FileAccess.Read, FileShare.Read, CompareBufferBytes))
            using (var fb = new FileStream(b, FileMode.Open, FileAccess.Read, FileShare.Read, CompareBufferBytes))
            {
                if (fa.Length != fb.Length)
                    return false;
                var ba = new byte[CompareBufferBytes];
                var bb = new byte[CompareBufferBytes];
                while (true)
                {
                    int na = ReadFull(fa, ba);
                    int nb = ReadFull(fb, bb);
                    if (na != nb)
                        return false;
                    if (na == 0)
                        return true;
                    for (int i = 0; i < na; i++)
                        if (ba[i] != bb[i])
                            return false;
                }
            }
        }

        private static int ReadFull(Stream s, byte[] buf)
        {
            int total = 0;
            while (total < buf.Length)
            {
                int n = s.Read(buf, total, buf.Length - total);
                if (n <= 0)
                    break;
                total += n;
            }
            return total;
        }

        /// <summary>The copy of a marker entry, which must exist with the recorded size; else it throws.</summary>
        internal static string CopyPathChecked(string copyDir, RewatchFileEntry m)
        {
            string copy = Path.Combine(copyDir, m.Path);
            var fi = new FileInfo(copy);
            if (!fi.Exists)
                throw new RewatchCopyDamagedException("return point copy missing path=" + m.Path);
            if (fi.Length != m.Size)
                throw new RewatchCopyDamagedException(string.Format(ic, "return point copy resized path={0} recorded={1} copy={2}",
                    m.Path, m.Size, fi.Length));
            return copy;
        }

        /// <summary>
        /// The content check of 6.2 and 6.4 (11.19): does a save-folder file still hold the
        /// return point's bytes for its marker entry? An older marker carries each file's entry
        /// SHA-1 and the file is hashed against it. A newer marker carries none: the file is
        /// compared byte for byte with its copy, which must exist with the recorded size (a
        /// copy missing or resized throws, the return point is damaged and the restore keeps
        /// the marker). Counts what it hashed and compared for the summary line.
        /// With <see cref="JudgeUnreadableFrom"/> (the recovery's decision) a file that cannot be
        /// read, on either side, is tried again for a moment and then judged by size and date:
        /// another program holding one file open for a second must not decide the player's save.
        /// Without it (the restore) the read failure is thrown.
        /// </summary>
        internal sealed class ContentCheck
        {
            private readonly string saveDir;
            private readonly string copyDir;
            internal int HashedFiles;
            internal long HashedBytes;
            internal int ComparedFiles;
            internal long ComparedBytes;
            /// <summary>The visit's start, to judge an unreadable file by its date; null throws instead.</summary>
            internal long? JudgeUnreadableFrom;
            internal int Unreadable;
            internal string FirstUnreadable;
            private int retriesLeft = UnreadableRetriesPerPass;

            internal ContentCheck(string saveDir, string pointDir)
            {
                this.saveDir = saveDir;
                copyDir = Path.Combine(pointDir, CopyDirName);
            }

            internal bool SameAsReturnPoint(RewatchFileEntry m, RewatchFileEntry c)
            {
                if (JudgeUnreadableFrom == null)
                    return ReadAndCompare(m, c);
                for (int attempt = 1; ; attempt++)
                {
                    try
                    {
                        return ReadAndCompare(m, c);
                    }
                    catch (Exception ex) when (!(ex is RewatchCopyDamagedException)
                        && (ex is IOException || ex is UnauthorizedAccessException))
                    {
                        if (attempt < UnreadableAttemptsPerFile && retriesLeft > 0)
                        {
                            retriesLeft--;
                            System.Threading.Thread.Sleep(UnreadableRetryMs);
                            continue;
                        }
                        Unreadable++;
                        if (FirstUnreadable == null)
                            FirstUnreadable = m.Path + " (" + ex.GetType().Name + ")";
                        return RewatchRecovery.IsUnreadableFileUnchanged(m, c, JudgeUnreadableFrom.Value);
                    }
                }
            }

            private bool ReadAndCompare(RewatchFileEntry m, RewatchFileEntry c)
            {
                string cur = Path.Combine(saveDir, c.Path);
                if (!string.IsNullOrEmpty(m.Sha1))
                {
                    c.Sha1 = Sha1Of(cur);
                    HashedFiles++;
                    HashedBytes += c.Size;
                    return string.Equals(c.Sha1, m.Sha1, StringComparison.OrdinalIgnoreCase);
                }
                string copy = CopyPathChecked(copyDir, m);
                bool equal = FilesEqual(cur, copy);
                ComparedFiles++;
                ComparedBytes += c.Size;
                return equal;
            }
        }

        /// <summary>
        /// Runs the content check for every current file the plan must decide by content
        /// (<see cref="RewatchRestorePlan.NeedsHash"/> at <paramref name="trustBefore"/>), keyed
        /// by the normalised path. With <paramref name="earlier"/>, a file not in
        /// <paramref name="recheck"/> whose size and time are those of
        /// <paramref name="earlierStat"/> keeps its earlier answer.
        /// </summary>
        internal static Dictionary<string, bool> CheckContent(IList<RewatchFileEntry> markerFiles,
            IList<RewatchFileEntry> current, long trustBefore, ContentCheck check,
            Dictionary<string, bool> earlier, Dictionary<string, RewatchFileEntry> earlierStat, HashSet<string> recheck)
        {
            var listed = new Dictionary<string, RewatchFileEntry>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < markerFiles.Count; i++)
                if (markerFiles[i] != null && !string.IsNullOrEmpty(markerFiles[i].Path))
                    listed[RewatchRestorePlan.Norm(markerFiles[i].Path)] = markerFiles[i];
            var same = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < current.Count; i++)
            {
                RewatchFileEntry c = current[i];
                string key = RewatchRestorePlan.Norm(c.Path);
                RewatchFileEntry m;
                if (!listed.TryGetValue(key, out m) || !RewatchRestorePlan.NeedsHash(m, c, trustBefore))
                    continue;
                bool was;
                RewatchFileEntry before;
                if (earlier != null && (recheck == null || !recheck.Contains(key))
                    && earlier.TryGetValue(key, out was) && earlierStat != null && earlierStat.TryGetValue(key, out before)
                    && before.Size == c.Size && before.MTimeUtcTicks == c.MTimeUtcTicks)
                {
                    same[key] = was;
                    continue;
                }
                same[key] = check.SameAsReturnPoint(m, c);
            }
            return same;
        }

        /// <summary>The plan's content answer from a check's results; a file with no answer reads as different.</summary>
        internal static Func<RewatchFileEntry, RewatchFileEntry, bool> SameFrom(Dictionary<string, bool> same)
        {
            return (m, c) =>
            {
                bool v;
                return same != null && same.TryGetValue(RewatchRestorePlan.Norm(c.Path), out v) && v;
            };
        }

        /// <summary>
        /// The recovery's full compare (6.4): every listed file present with its recorded size
        /// has its content checked (no size and time prefilter; a file that cannot be read is
        /// judged by size and date), then the plan. Throws <see cref="RewatchCopyDamagedException"/>
        /// on a damaged copy, and on a folder that cannot be listed.
        /// </summary>
        internal static RewatchRestorePlan PlanFull(string saveDir, string pointDir, RewatchMarker marker,
            out List<RewatchFileEntry> current, out ContentCheck check)
        {
            current = ListFolder(saveDir, hash: false);
            check = new ContentCheck(saveDir, pointDir) { JudgeUnreadableFrom = marker.StartedUtcTicks };
            Dictionary<string, bool> same = CheckContent(marker.Files, current, long.MinValue, check, null, null, null);
            return RewatchRestorePlan.Compute(marker.Files, current, long.MinValue, SameFrom(same),
                visitStartedUtcTicks: marker.StartedUtcTicks);
        }

        // ------------------------------------------------------------------ prepare (5.2 steps 3-4)

        internal struct CopyStats
        {
            internal int Files;
            internal long Bytes;
            internal string Digest;
        }

        /// <summary>
        /// Copies <paramref name="saveDir"/> into <c>pointDir/copy/</c> (every file but the
        /// contents of <c>Backup/</c>, whose names are only listed) and returns the listing:
        /// each file's path, size and last write time, no digest (11.19: the copy itself is the
        /// reference the restore compares with). Each copy is checked to have the listed size.
        /// Throws on an I/O failure (the caller discards the partial copy).
        /// </summary>
        internal static List<RewatchFileEntry> CopyFolder(string saveDir, string pointDir, out CopyStats stats)
        {
            stats = default(CopyStats);
            List<RewatchFileEntry> listing = ListFolder(saveDir, hash: false);
            string copyDir = Path.Combine(pointDir, CopyDirName);
            if (Directory.Exists(copyDir))
                Directory.Delete(copyDir, true);
            Directory.CreateDirectory(copyDir);
            for (int i = 0; i < listing.Count; i++)
            {
                RewatchFileEntry f = listing[i];
                if (f.IsBackupName)
                    continue;
                string src = Path.Combine(saveDir, f.Path);
                string dst = Path.Combine(copyDir, f.Path);
                string dstDir = Path.GetDirectoryName(dst);
                if (!string.IsNullOrEmpty(dstDir))
                    Directory.CreateDirectory(dstDir);
                File.Copy(src, dst, true);
                long copied = new FileInfo(dst).Length;
                if (copied != f.Size)
                    throw new IOException(string.Format(ic, "copy size differs path={0} listed={1} copy={2}",
                        f.Path, f.Size, copied));
                stats.Files++;
                stats.Bytes += f.Size;
            }
            stats.Digest = RewatchMarker.ShortListingDigest(listing);
            return listing;
        }

        /// <summary>Deletes a return point (copy and marker). Never throws.</summary>
        internal static void Discard(string pointDir, string reason)
        {
            try
            {
                if (Directory.Exists(pointDir))
                    Directory.Delete(pointDir, true);
                ParsekLog.Verbose(RewatchDecisions.Tag, "return point discarded reason=" + (reason ?? "(none)")
                    + " dir=" + Path.GetFileName(pointDir));
            }
            catch (Exception ex)
            {
                ParsekLog.Warn(RewatchDecisions.Tag, "return point discard failed reason=" + (reason ?? "(none)")
                    + " " + ex.GetType().Name + ": " + ex.Message);
            }
        }

        /// <summary>
        /// The whole of 5.2 for <paramref name="folder"/>: stub marker, the entry save (through
        /// <paramref name="entrySave"/>, stock's refreshing string overload in the game), the
        /// copy and the Ready marker. On any failure the partial point is deleted and the
        /// problem returned; the folder then holds at most the entry save.
        /// </summary>
        internal static string Prepare(string saveDir, string pointDir, RewatchMarker marker, Func<string> entrySave)
        {
            var sw = Stopwatch.StartNew();
            try
            {
                marker.Phase = RewatchMarkerPhase.Copying;
                marker.RecoveryRule = RewatchMarker.CurrentRecoveryRule;
                marker.Files.Clear();
                WriteMarker(pointDir, marker);
                string saved = entrySave != null ? entrySave() : null;
                if (entrySave != null && string.IsNullOrEmpty(saved))
                {
                    Discard(pointDir, "entry-save-failed");
                    return "entry-save-failed";
                }
                long saveMs = sw.ElapsedMilliseconds;
                CopyStats stats;
                List<RewatchFileEntry> listing = CopyFolder(saveDir, pointDir, out stats);
                marker.Files.AddRange(listing);
                marker.Phase = RewatchMarkerPhase.Ready;
                WriteMarker(pointDir, marker);
                sw.Stop();
                ParsekLog.Info(RewatchDecisions.Tag, string.Format(ic,
                    "Return point saved folder={0} files={1} bytes={2} ms={3} saveMs={4} copyMs={5} reference=copy digest={6}",
                    marker.SaveFolder ?? "(none)", stats.Files, stats.Bytes, sw.ElapsedMilliseconds, saveMs,
                    sw.ElapsedMilliseconds - saveMs, stats.Digest));
                return null;
            }
            catch (Exception ex)
            {
                ParsekLog.Warn(RewatchDecisions.Tag, "return point failed " + ex.GetType().Name + ": " + ex.Message);
                Discard(pointDir, "prepare-failed");
                return "copy-failed";
            }
        }

        // ------------------------------------------------------------------ restore (6.2)

        internal struct RestoreOutcome
        {
            internal bool Ok;
            internal bool Verified;
            internal int Restored;
            internal int Deleted;
            internal int Unchanged;
            internal int BackupMissing;
            /// <summary>Files not in the return point and older than the visit, still in place after the restore.</summary>
            internal int LeftAlone;
            /// <summary>Listed files the size and time prefilter vouched for (not hashed).</summary>
            internal int StatOnly;
            internal int HashedFiles;
            internal long HashedBytes;
            /// <summary>Files compared byte for byte with their copy (a marker with no entry digests).</summary>
            internal int ComparedFiles;
            internal long ComparedBytes;
            internal string Problem;
        }

        /// <summary>
        /// 6.2 over a marker that is Ready or Restoring: phase Restoring; list the folder by
        /// size and last write time, check the content of only the files the size and time
        /// prefilter cannot vouch for (<see cref="RewatchRestorePlan.NeedsHash"/>; a byte
        /// comparison with the copy, or a hash against an older marker's entry digest,
        /// <see cref="ContentCheck"/>), plan; copy back what is missing or differs (each source
        /// copy must have its recorded size), delete what the marker does not list and the visit
        /// wrote (an older extra is left alone; a listed <c>Backup/</c> name that is gone is a
        /// Warn only); verify: every file copied back is
        /// checked again against the copy, every other file listed again by size and time (and
        /// checked again when the prefilter does not vouch for it and it changed since the plan);
        /// on a clean verify phase Restored, then (with <paramref name="discardOnSuccess"/>) the
        /// copy and the marker are deleted, else the caller deletes them later. A mismatch after
        /// the restore, or a damaged copy, keeps the marker for the next start's recovery.
        /// <paramref name="logPrefix"/> heads the one summary line (<c>Return restore</c>, or the
        /// recovery's own).
        /// </summary>
        internal static RestoreOutcome Restore(string saveDir, string pointDir, string logPrefix,
            bool discardOnSuccess = true)
        {
            var sw = Stopwatch.StartNew();
            var outcome = new RestoreOutcome();
            RewatchMarker marker = ReadMarker(pointDir);
            if (marker == null)
            {
                outcome.Problem = "no-marker";
                ParsekLog.Error(RewatchDecisions.Tag, "Return restore refused: no marker in " + Path.GetFileName(pointDir));
                return outcome;
            }
            string folder = marker.SaveFolder ?? Path.GetFileName(saveDir);
            if (IsSkipped(saveDir, marker))
            {
                outcome.Problem = "recovery-skipped";
                ParsekLog.Error(RewatchDecisions.Tag, "Return restore refused: the recovery gave this return point up folder=" + folder);
                return outcome;
            }
            try
            {
                marker.Phase = RewatchMarkerPhase.Restoring;
                WriteMarker(pointDir, marker);

                long trustBefore = RewatchRestorePlan.StatTrustBefore(marker.StartedUtcTicks);
                var listed = new Dictionary<string, RewatchFileEntry>(StringComparer.OrdinalIgnoreCase);
                for (int i = 0; i < marker.Files.Count; i++)
                    if (marker.Files[i] != null && !string.IsNullOrEmpty(marker.Files[i].Path))
                        listed[RewatchRestorePlan.Norm(marker.Files[i].Path)] = marker.Files[i];
                var check = new ContentCheck(saveDir, pointDir);
                List<RewatchFileEntry> current = ListFolder(saveDir, hash: false);
                var planStat = new Dictionary<string, RewatchFileEntry>(StringComparer.OrdinalIgnoreCase);
                for (int i = 0; i < current.Count; i++)
                    planStat[RewatchRestorePlan.Norm(current[i].Path)] = current[i];
                Dictionary<string, bool> planSame = CheckContent(marker.Files, current, trustBefore, check, null, null, null);
                RewatchRestorePlan plan = RewatchRestorePlan.Compute(marker.Files, current, trustBefore, SameFrom(planSame),
                    visitStartedUtcTicks: marker.StartedUtcTicks);
                string copyDir = Path.Combine(pointDir, CopyDirName);
                for (int i = 0; i < plan.Restore.Count; i++)
                {
                    RewatchFileEntry m;
                    string src = listed.TryGetValue(plan.Restore[i], out m)
                        ? CopyPathChecked(copyDir, m) : Path.Combine(copyDir, plan.Restore[i]);
                    string dst = Path.Combine(saveDir, plan.Restore[i]);
                    string dstDir = Path.GetDirectoryName(dst);
                    if (!string.IsNullOrEmpty(dstDir))
                        Directory.CreateDirectory(dstDir);
                    File.Copy(src, dst, true);
                }
                for (int i = 0; i < plan.Delete.Count; i++)
                {
                    string p = Path.Combine(saveDir, plan.Delete[i]);
                    if (File.Exists(p))
                        File.Delete(p);
                }
                for (int i = 0; i < plan.BackupMissing.Count; i++)
                    ParsekLog.Warn(RewatchDecisions.Tag, "listed backup gone during the visit path=" + plan.BackupMissing[i]);

                outcome.Restored = plan.Restore.Count;
                outcome.Deleted = plan.Delete.Count;
                outcome.Unchanged = plan.Unchanged.Count;
                outcome.BackupMissing = plan.BackupMissing.Count;

                // Verify: every file copied back is checked again (against the copy, or an older
                // marker's digest); every other file is listed again and keeps its plan-time
                // answer only while its size and time did not move since. A copied-back file
                // that the size and time prefilter would vouch for (File.Copy keeps the time) is
                // still checked: NeedsHash below is asked only for files not copied back.
                var copiedBack = new HashSet<string>(plan.Restore, StringComparer.OrdinalIgnoreCase);
                List<RewatchFileEntry> after = ListFolder(saveDir, hash: false);
                var verifySame = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
                for (int i = 0; i < after.Count; i++)
                {
                    RewatchFileEntry a = after[i];
                    string key = RewatchRestorePlan.Norm(a.Path);
                    RewatchFileEntry m;
                    if (!copiedBack.Contains(key) || !listed.TryGetValue(key, out m) || m.IsBackupName)
                        continue;
                    if (a.Size != m.Size)
                        continue;
                    verifySame[key] = check.SameAsReturnPoint(m, a);
                }
                Dictionary<string, bool> rest = CheckContent(marker.Files, after, trustBefore, check, planSame, planStat,
                    copiedBack);
                foreach (var kv in rest)
                    if (!copiedBack.Contains(kv.Key))
                        verifySame[kv.Key] = kv.Value;
                RewatchRestorePlan verifyPlan = RewatchRestorePlan.Compute(marker.Files, after, trustBefore,
                    SameFrom(verifySame), copiedBack, marker.StartedUtcTicks);
                // Counted after the restore, so the number says the files are still there.
                outcome.LeftAlone = verifyPlan.LeftAlone.Count;
                outcome.Verified = verifyPlan.Restore.Count == 0 && verifyPlan.Delete.Count == 0;
                outcome.StatOnly = plan.StatOnly;
                outcome.HashedFiles = check.HashedFiles;
                outcome.HashedBytes = check.HashedBytes;
                outcome.ComparedFiles = check.ComparedFiles;
                outcome.ComparedBytes = check.ComparedBytes;
                ParsekLog.Info(RewatchDecisions.Tag, string.Format(ic,
                    "{0} folder={1} restored={2} deleted={3} unchanged={4} verified={5} statOnly={6} hashed={7} hashedBytes={8} compared={9} comparedBytes={10} ms={11} leftAlone={12}",
                    logPrefix ?? "Return restore", folder, outcome.Restored, outcome.Deleted, outcome.Unchanged,
                    outcome.Verified, outcome.StatOnly, check.HashedFiles, check.HashedBytes, check.ComparedFiles,
                    check.ComparedBytes, sw.ElapsedMilliseconds, outcome.LeftAlone));
                if (outcome.LeftAlone > 0)
                    ParsekLog.Info(RewatchDecisions.Tag, string.Format(ic,
                        "restore left alone folder={0} files={1}: not in the return point and older than the visit, first={2}",
                        folder, outcome.LeftAlone, verifyPlan.FirstLeftAlone()));
                if (outcome.Restored + outcome.Deleted > 0)
                    ParsekLog.Verbose(RewatchDecisions.Tag, "restore first changed paths: " + plan.FirstChanged());
                if (!outcome.Verified)
                {
                    ParsekLog.Error(RewatchDecisions.Tag, string.Format(ic,
                        "Return restore re-digest mismatch folder={0} stillDifferent={1} first={2}; marker kept",
                        folder, verifyPlan.Restore.Count + verifyPlan.Delete.Count, verifyPlan.FirstChanged()));
                    outcome.Problem = "redigest-mismatch";
                    return outcome;
                }

                marker.Phase = RewatchMarkerPhase.Restored;
                WriteMarker(pointDir, marker);
                if (!discardOnSuccess)
                {
                    outcome.Ok = true;
                    return outcome;
                }
                // The save is back and the marker says so: a copy that cannot be deleted now
                // (another program holds one of its files) is swept at the next start.
                outcome.Ok = true;
                try
                {
                    string copy = Path.Combine(pointDir, CopyDirName);
                    if (Directory.Exists(copy))
                        Directory.Delete(copy, true);
                }
                catch (Exception ex)
                {
                    ParsekLog.Warn(RewatchDecisions.Tag, "Return restore: the copy could not be deleted folder=" + folder + " "
                        + ex.GetType().Name + ": " + ex.Message + "; the next start sweeps it");
                    return outcome;
                }
                Discard(pointDir, "restored");
                return outcome;
            }
            catch (Exception ex)
            {
                ParsekLog.Error(RewatchDecisions.Tag, "Return restore failed folder=" + folder + " "
                    + ex.GetType().Name + ": " + ex.Message + "; marker kept");
                outcome.Problem = "restore-threw";
                return outcome;
            }
        }

        /// <summary>The bytes of a folder (the disk gate's input); -1 when unreadable.</summary>
        internal static long FolderBytes(string dir)
        {
            try
            {
                if (!Directory.Exists(dir)) return 0;
                long total = 0;
                foreach (string f in Directory.GetFiles(dir, "*", SearchOption.AllDirectories))
                    total += new FileInfo(f).Length;
                return total;
            }
            catch (Exception)
            {
                return -1;
            }
        }

        /// <summary>Free bytes on the drive holding <paramref name="dir"/>; -1 when unknown.</summary>
        internal static long FreeBytes(string dir)
        {
            try
            {
                string root = Path.GetPathRoot(Path.GetFullPath(dir));
                if (string.IsNullOrEmpty(root)) return -1;
                return new DriveInfo(root).AvailableFreeSpace;
            }
            catch (Exception)
            {
                return -1;
            }
        }
    }
}
