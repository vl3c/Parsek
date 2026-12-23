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
        /// <summary>
        /// Where a put-back makes its files ready before it swaps them in, relative to the save
        /// folder: a rename needs both ends on one drive, and <c>saves</c> may be a link to another.
        /// </summary>
        internal const string StagingRelativeDir = "Parsek/RewatchStaging";
        private static readonly CultureInfo ic = CultureInfo.InvariantCulture;

        /// <summary>Test seam: the directory that holds every return point (null = the game's).</summary>
        internal static string RootOverrideForTesting;

        // ------------------------------------------------------------------ paths (live)

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static string ReturnPointsRoot()
        {
            if (RootOverrideForTesting != null)
                return RootOverrideForTesting;
            return ReturnPointsRootUnder(KSPUtil.ApplicationRootPath);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static string SaveDirFor(string folder)
        {
            return SaveDirUnder(KSPUtil.ApplicationRootPath, folder);
        }

        /// <summary>
        /// Pure: the return points' folder in the game folder <paramref name="applicationRoot"/>.
        /// KSP names its folder as <c>.../KSP_x64_Data/../</c>, and Windows counts those characters
        /// against its limit of 259 for a whole file path, which the longest file of a copy (a
        /// quarantined recording version) comes close to: resolved first, so a long game folder or
        /// save name does not refuse the visit for them. Resolving follows no link.
        /// </summary>
        internal static string ReturnPointsRootUnder(string applicationRoot)
        {
            return Path.Combine(Path.Combine(Path.Combine(Path.Combine(
                ResolvedRoot(applicationRoot), "GameData"), "Parsek"), "PluginData"), "Rewatch");
        }

        /// <summary>Pure: a save's folder in the game folder, resolved the same way.</summary>
        internal static string SaveDirUnder(string applicationRoot, string folder)
        {
            return Path.Combine(Path.Combine(ResolvedRoot(applicationRoot), "saves"), folder ?? "");
        }

        private static string ResolvedRoot(string applicationRoot)
        {
            return string.IsNullOrEmpty(applicationRoot) ? "" : Path.GetFullPath(applicationRoot);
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
        /// in phase Ready or Restoring and no recovery gave it up (6.4). A marker another program
        /// holds is yes, because the recovery waits for it. Any other unreadable marker is no: the
        /// recovery keeps it and restores nothing from it.
        /// </summary>
        internal static bool WillBePutBack(string root, string folder, string saveDir)
        {
            if (string.IsNullOrEmpty(folder))
                return false;
            RewatchMarker marker = ReadMarker(PointDirFor(root, folder), out bool held);
            if (marker == null)
                return held && !UndatedSkipNoteCovers(saveDir, long.MinValue);
            return (marker.Phase == RewatchMarkerPhase.Ready || marker.Phase == RewatchMarkerPhase.Restoring)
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
            bool held;
            RewatchMarker m = ReadMarkerFile(tmp, out held);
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
            bool held;
            return ReadMarker(pointDir, out held);
        }

        /// <summary>The marker, or null; <paramref name="held"/>: another program still held its file after the tries.</summary>
        internal static RewatchMarker ReadMarker(string pointDir, out bool held)
        {
            return ReadMarkerFile(Path.Combine(pointDir, MarkerFileName), out held);
        }

        private static RewatchMarker ReadMarkerFile(string path, out bool held)
        {
            held = false;
            if (!File.Exists(path))
                return null;
            try
            {
                ConfigNode root = null;
                FileIOUtils.RetryWhileHeld(last => root = ConfigNode.Load(path), new FileIOUtils.HeldFileBudget());
                return RewatchMarker.FromNode(root);
            }
            catch (Exception ex)
            {
                held = FileIOUtils.IsHeldFile(ex);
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

        /// <summary>
        /// The note for a return point given up while its marker could not be read, relative to the
        /// save folder. With no start to name, it holds the moment of the give-up and speaks for
        /// every visit started before it; the next visit deletes it.
        /// </summary>
        internal const string UndatedSkipNoteRelativePath = "Parsek/rewatch-skipped.txt";
        private const string UndatedSkipNoteKey = "givenUpUtcTicks=";

        /// <summary>The recovery gave this return point up at some start: by its marker, or by a note in the save folder.</summary>
        internal static bool IsSkipped(string saveDir, RewatchMarker marker)
        {
            return marker != null && (marker.Phase == RewatchMarkerPhase.Skipped
                || File.Exists(SkipNotePath(saveDir, marker.StartedUtcTicks))
                || UndatedSkipNoteCovers(saveDir, marker.StartedUtcTicks));
        }

        /// <summary>
        /// The undated note speaks for a visit started at <paramref name="startedUtcTicks"/>
        /// (<c>long.MinValue</c>: not known). One that cannot be read does: a skip keeps the copy.
        /// </summary>
        internal static bool UndatedSkipNoteCovers(string saveDir, long startedUtcTicks)
        {
            string path = Path.Combine(saveDir, UndatedSkipNoteRelativePath);
            if (!File.Exists(path))
                return false;
            try
            {
                string text = File.ReadAllText(path);
                int at = text.IndexOf(UndatedSkipNoteKey, StringComparison.Ordinal);
                long givenUp;
                return at < 0 || !long.TryParse(text.Substring(at + UndatedSkipNoteKey.Length).Trim(), NumberStyles.Integer, ic, out givenUp)
                    || startedUtcTicks <= givenUp;
            }
            catch (Exception ex)
            {
                ParsekLog.Warn(RewatchDecisions.Tag, "recovery: the skip note could not be read " + ex.GetType().Name + ": " + ex.Message);
                return true;
            }
        }

        /// <summary>
        /// Gives a return point up for good (6.4): no later start restores from it, whatever the
        /// folder holds then, and its copy is never lost. The marker's phase is written first, then
        /// the copy becomes a save of its own beside the save (<paramref name="keepAsSave"/>, which
        /// returns its name or null). When it cannot, the whole directory is moved out of
        /// the return points' root under its own name. Either way the save can be rewatched again;
        /// a crash in between leaves the phase, and the next start goes on from there. When the marker cannot be written a note in the save folder
        /// stands for it: going on playing needs that folder writable, so a save that can be
        /// played on can also record the skip. <paramref name="noteInSave"/> is false for a save
        /// folder that is gone: a note would make it anew. Returns the kept directory's name, or
        /// null while it is still in the root. With <paramref name="final"/> false nothing took the
        /// skip (<paramref name="held"/>: because another program held the note), so the save must
        /// not open. Never throws.
        /// </summary>
        internal static string GiveUp(string saveDir, string pointDir, RewatchMarker marker, string reason,
            Func<string> keepAsSave, out bool final, out bool held, out string ownSave, bool noteInSave = true)
        {
            string recorded = null;
            held = false;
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
                    string note = SkipNotePath(saveDir, marker.StartedUtcTicks);
                    if (noteInSave && (File.Exists(note) || WriteSkipNote(note,
                        "recoverySkipped startedUtcTicks=" + marker.StartedUtcTicks.ToString(ic), out held)))
                        recorded = "note";
                }
            }
            DeleteStaging(saveDir);
            ownSave = keepAsSave();
            string kept = ownSave == null ? MoveToKept(pointDir, marker.StartedUtcTicks) : null;
            string line = "recovery: skip is final folder=" + Path.GetFileName(pointDir) + " reason=" + reason
                + " recorded=" + (recorded ?? "none") + " keptAs=" + (kept ?? "-") + " ownSave=" + (ownSave ?? "-");
            final = recorded != null || kept != null || ownSave != null;
            if (!final)
                ParsekLog.Warn(RewatchDecisions.Tag, line + ": nothing could be written; the save does not open until something can");
            else
                ParsekLog.Info(RewatchDecisions.Tag, line);
            return kept;
        }

        /// <summary>
        /// <see cref="GiveUp"/> for a return point whose marker cannot be read: the directory is
        /// moved, or else the undated note is written. The marker may read again at a later
        /// start, so with neither (<paramref name="final"/> false) the save must not open.
        /// </summary>
        internal static string GiveUpUnread(string saveDir, string pointDir, out bool final, out bool held)
        {
            long now = DateTime.UtcNow.Ticks;
            held = false;
            // No marker says when the visit started: the kept name carries the moment it was given up.
            string kept = MoveToKept(pointDir, now);
            // A save folder that is gone takes no note: that would make it anew.
            bool noted = kept == null && Directory.Exists(saveDir) && WriteSkipNote(Path.Combine(saveDir, UndatedSkipNoteRelativePath),
                "recoverySkipped " + UndatedSkipNoteKey + now.ToString(ic), out held);
            final = kept != null || noted;
            ParsekLog.Warn(RewatchDecisions.Tag, "recovery: folder=" + Path.GetFileName(pointDir)
                + " given up with no readable marker recorded=" + (noted ? "note" : "none") + " keptAs=" + (kept ?? "-")
                + (final ? "" : ": nothing could be written; the save does not open until something can"));
            return kept;
        }

        private static bool WriteSkipNote(string path, string text, out bool held)
        {
            held = false;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                File.WriteAllText(path, text);
                return true;
            }
            catch (Exception ex)
            {
                held = FileIOUtils.IsHeldFile(ex);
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
        internal static string MoveToKept(string pointDir, long startedUtcTicks)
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
                RewatchInUseLock.Release(pointDir);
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
        /// <c>Backup/</c> are listed by name and size only, and a put-back's own staging folder is
        /// not listed. With <paramref name="hash"/> the other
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
                if (rel.StartsWith(StagingRelativeDir + "/", StringComparison.OrdinalIgnoreCase))
                    continue;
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
        /// SHA-1 and the file is hashed against it. A newer marker carries only the career file's:
        /// any other file is compared byte for byte with its copy. A copy that is missing or
        /// resized cannot be compared with, so the file is judged by size and date: a file with
        /// the recorded date needs no copy. Counts what it hashed and compared for the summary line.
        /// A file that cannot be read, on either side, is tried again for a moment: another
        /// program holding one file open for a second must not decide the player's save. After
        /// that the recovery's decision (<see cref="ForRecoveryDecision"/>) judges it by size and
        /// date, and the restore reads it as different, so its copy is put back. The decision also
        /// reads other bytes under the recorded size and date as damage, not as a change.
        /// </summary>
        internal sealed class ContentCheck
        {
            private readonly string saveDir;
            private readonly string copyDir;
            internal int HashedFiles;
            internal long HashedBytes;
            internal int ComparedFiles;
            internal long ComparedBytes;
            /// <summary>The recovery's decision: a file that cannot be read, or whose bytes are not
            /// those of its recorded size and date, is judged by its date.</summary>
            internal bool ForRecoveryDecision;
            internal int Unreadable;
            internal string FirstUnreadable;
            /// <summary>Files judged by size and date because their copy is missing or resized, or
            /// because they or their copy hold other bytes under the recorded size and date.</summary>
            internal int DamagedCopies;
            private readonly long startedUtcTicks;
            private int retriesLeft = UnreadableRetriesPerPass;

            internal ContentCheck(string saveDir, string pointDir, long startedUtcTicks)
            {
                this.saveDir = saveDir;
                this.startedUtcTicks = startedUtcTicks;
                copyDir = Path.Combine(pointDir, CopyDirName);
            }

            internal bool SameAsReturnPoint(RewatchFileEntry m, RewatchFileEntry c)
            {
                for (int attempt = 1; ; attempt++)
                {
                    try
                    {
                        if (ReadAndCompare(m, c))
                            return true;
                        if (!ForRecoveryDecision || !RewatchRecovery.HasRecordedSizeAndDate(m, c))
                            return false;
                        DamagedCopies++;
                        ParsekLog.Verbose(RewatchDecisions.Tag, "other bytes under the recorded size and date path=" + m.Path
                            + "; damaged, not changed before the visit");
                        return true;
                    }
                    catch (RewatchCopyDamagedException ex)
                    {
                        DamagedCopies++;
                        ParsekLog.Verbose(RewatchDecisions.Tag, ex.Message + "; the save's own file is judged by size and date");
                        return RewatchRecovery.IsUnreadableFileUnchanged(m, c, startedUtcTicks);
                    }
                    catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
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
                        return ForRecoveryDecision && RewatchRecovery.IsUnreadableFileUnchanged(m, c, startedUtcTicks);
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
            StringComparer paths = RewatchRestorePlan.PathComparerFor(markerFiles);
            var listed = new Dictionary<string, RewatchFileEntry>(paths);
            for (int i = 0; i < markerFiles.Count; i++)
                if (markerFiles[i] != null && !string.IsNullOrEmpty(markerFiles[i].Path))
                    listed[RewatchRestorePlan.Norm(markerFiles[i].Path)] = markerFiles[i];
            var same = new Dictionary<string, bool>(paths);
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
        /// judged by size and date, and so is one whose copy is damaged), then the plan. Throws on
        /// a folder that cannot be listed.
        /// </summary>
        internal static RewatchRestorePlan PlanFull(string saveDir, string pointDir, RewatchMarker marker,
            out List<RewatchFileEntry> current, out ContentCheck check)
        {
            current = ListFolder(saveDir, hash: false);
            check = new ContentCheck(saveDir, pointDir, marker.StartedUtcTicks) { ForRecoveryDecision = true };
            Dictionary<string, bool> same = CheckContent(marker.Files, current, long.MinValue, check, null, null, null);
            return RewatchRestorePlan.Compute(marker.Files, current, long.MinValue, SameFrom(same),
                visitStartedUtcTicks: marker.StartedUtcTicks);
        }

        /// <summary>
        /// What the save folder's career file says about itself (6.4). Throws when another program
        /// holds it past the usual tries.
        /// </summary>
        internal static RewatchCareerFacts ReadCareerFacts(string saveDir, bool sameAsCopy)
        {
            var facts = new RewatchCareerFacts { SameAsCopy = sameAsCopy, ClockUT = double.NaN, SavedAtUT = double.NaN };
            string path = Path.Combine(saveDir, RewatchRestorePlan.CareerFileName);
            // Stock's parser throws on an emptied file.
            var file = new FileInfo(path);
            if (!file.Exists || file.Length == 0)
                return facts;
            ConfigNode root = null;
            try
            {
                FileIOUtils.RetryWhileHeld(last => root = ConfigNode.Load(path), new FileIOUtils.HeldFileBudget());
            }
            catch (Exception ex) when (!(ex is IOException) && !(ex is UnauthorizedAccessException))
            {
                // Text the parser gives up on: nothing is known of it, so it may be anybody's play.
                ParsekLog.Warn(RewatchDecisions.Tag, "recovery: the career file cannot be parsed " + ex.GetType().Name + ": " + ex.Message);
                facts.HasGame = true;
                return facts;
            }
            ConfigNode game = root != null ? root.GetNode("GAME") : null;
            if (game == null)
                return facts;
            facts.HasGame = true;
            ConfigNode parsek = SavedAtUTStamp.FindParsekScenarioNode(game);
            facts.VisitStamp = RewatchVisitStamp.Read(parsek);
            facts.SavedAtUT = ReadDouble(parsek, SavedAtUTStamp.Key);
            facts.ClockUT = ReadDouble(game.GetNode("FLIGHTSTATE"), "UT");
            return facts;
        }

        private static double ReadDouble(ConfigNode node, string key)
        {
            double value;
            return node != null && double.TryParse(node.GetValue(key), NumberStyles.Float, ic, out value) ? value : double.NaN;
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
        /// each file's path, size and last write time, and a digest for the career file only (11.19:
        /// the copy itself is the reference the restore compares the others with). Each copy is
        /// checked to have the listed size and is never read-only; the copies of the files a visit
        /// rewrites are flushed to the disk, because they are the ones a crash needs.
        /// Throws on an I/O failure (the caller discards the partial copy).
        /// </summary>
        internal static List<RewatchFileEntry> CopyFolder(string saveDir, string pointDir, out CopyStats stats)
        {
            stats = default(CopyStats);
            List<RewatchFileEntry> listing = ListFolder(saveDir, hash: false);
            string copyDir = Path.Combine(pointDir, CopyDirName);
            if (Directory.Exists(copyDir))
                DeleteTree(copyDir);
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
                FileIOUtils.ClearReadOnly(dst);
                long copied = new FileInfo(dst).Length;
                if (copied != f.Size)
                    throw new IOException(string.Format(ic, "copy size differs path={0} listed={1} copy={2}",
                        f.Path, f.Size, copied));
                if (IsRewrittenByEveryVisit(f.Path))
                    FileIOUtils.TryFlushFileToDisk(dst, RewatchDecisions.Tag);
                if (RewatchRestorePlan.IsCareerFile(f.Path))
                    f.Sha1 = Sha1Of(src);
                stats.Files++;
                stats.Bytes += f.Size;
            }
            stats.Digest = RewatchMarker.ShortListingDigest(listing);
            return listing;
        }

        /// <summary>Pure: the files every visit writes: the career file, its load-list entry and Parsek's mirrors.</summary>
        internal static bool IsRewrittenByEveryVisit(string path)
        {
            string p = RewatchRestorePlan.Norm(path);
            return RewatchRestorePlan.IsCareerFile(p)
                || string.Equals(p, "persistent.loadmeta", StringComparison.OrdinalIgnoreCase)
                || p.StartsWith("Parsek/GameState/", StringComparison.OrdinalIgnoreCase);
        }

        // Windows refuses to delete a read-only file, and a return point made before its copies
        // were cleared of the flag may hold some: then the flags go first.
        private static void DeleteTree(string dir)
        {
            try
            {
                Directory.Delete(dir, true);
            }
            catch (UnauthorizedAccessException)
            {
                if (!Directory.Exists(dir))
                    return;
                foreach (string f in Directory.GetFiles(dir, "*", SearchOption.AllDirectories))
                    FileIOUtils.ClearReadOnly(f);
                Directory.Delete(dir, true);
            }
        }

        private static void DeleteStaging(string saveDir)
        {
            string dir = Path.Combine(saveDir, StagingRelativeDir);
            try
            {
                if (Directory.Exists(dir))
                    DeleteTree(dir);
            }
            catch (Exception ex)
            {
                ParsekLog.Warn(RewatchDecisions.Tag, "put-back staging folder could not be deleted " + ex.GetType().Name + ": "
                    + ex.Message + "; the next put-back deletes it");
            }
        }

        /// <summary>Deletes a return point (copy and marker). Never throws.</summary>
        internal static void Discard(string pointDir, string reason)
        {
            try
            {
                RewatchInUseLock.Release(pointDir);
                if (Directory.Exists(pointDir))
                    DeleteTree(pointDir);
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
                RewatchInUseLock.Take(pointDir);
                // An older give-up's note must not speak for this visit.
                string oldNote = Path.Combine(saveDir, UndatedSkipNoteRelativePath);
                if (File.Exists(oldNote))
                {
                    FileIOUtils.ClearReadOnly(oldNote);
                    File.Delete(oldNote);
                }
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
            /// <summary>Needed files whose copy is missing, resized or wrong: left as they are, named in the log.</summary>
            internal int Damaged;
            /// <summary>Files that refused the change and were left behind (only with <c>finishAnyway</c>).</summary>
            internal int LeftBehind;
            /// <summary>The first file that refused the change, or null.</summary>
            internal string ProblemPath;
            /// <summary>That file is in use or locked, rather than failing for another reason (a full disk).</summary>
            internal bool ProblemHeld;
            internal string Problem;
        }

        internal const string ProblemCareerCopyDamaged = "career-copy-damaged";
        internal const string ProblemFilesRefused = "files-refused";

        /// <summary>
        /// 6.2 over a marker that is Ready or Restoring: phase Restoring; list the folder by
        /// size and last write time, check the content of only the files the size and time
        /// prefilter cannot vouch for (<see cref="RewatchRestorePlan.NeedsHash"/>,
        /// <see cref="ContentCheck"/>), plan. Then, in this order:
        /// <list type="number">
        /// <item>every copy the plan needs is checked. A damaged copy of the career file ends it
        /// here with nothing touched (<see cref="ProblemCareerCopyDamaged"/>); any other damaged
        /// copy is named in the log and its file left as it is;</item>
        /// <item>the needed files are copied into the staging folder and checked again;</item>
        /// <item>every file but the career file is swapped in by a rename, the visit's own files
        /// are deleted (an older extra is left alone; a listed <c>Backup/</c> name that is gone is
        /// a Warn only), and the result is compared with the return point;</item>
        /// <item>only when all of that worked, the career file is swapped in, by a rename too. So
        /// at every moment it is one whole file, and it is the player's own only when everything
        /// else is.</item>
        /// </list>
        /// Then phase Restored, and (with <paramref name="discardOnSuccess"/>) the copy and the
        /// marker are deleted, else the caller deletes them later. A file another program holds is
        /// tried again for a moment (<see cref="FileIOUtils.RetryWhileHeld"/>); one that still
        /// refuses keeps the marker and the outcome names it. With <paramref name="finishAnyway"/>
        /// such a file is left behind instead and the career file goes in all the same: the
        /// outcome is then Ok with <c>LeftBehind</c> set, the phase stays Restoring, and the caller
        /// closes the point. <paramref name="logPrefix"/> heads the one summary line
        /// (<c>Return restore</c>, or the recovery's own).
        /// </summary>
        internal static RestoreOutcome Restore(string saveDir, string pointDir, string logPrefix,
            bool discardOnSuccess = true, bool finishAnyway = false)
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
                var budget = new FileIOUtils.HeldFileBudget();
                // A marker that already says so needs no write, which a full disk would refuse.
                if (marker.Phase != RewatchMarkerPhase.Restoring)
                {
                    marker.Phase = RewatchMarkerPhase.Restoring;
                    FileIOUtils.RetryWhileHeld(last => WriteMarker(pointDir, marker), budget);
                }
                DeleteStaging(saveDir);

                long trustBefore = RewatchRestorePlan.StatTrustBefore(marker.StartedUtcTicks);
                StringComparer paths = RewatchRestorePlan.PathComparerFor(marker.Files);
                var listed = new Dictionary<string, RewatchFileEntry>(paths);
                for (int i = 0; i < marker.Files.Count; i++)
                    if (marker.Files[i] != null && !string.IsNullOrEmpty(marker.Files[i].Path))
                        listed[RewatchRestorePlan.Norm(marker.Files[i].Path)] = marker.Files[i];
                var check = new ContentCheck(saveDir, pointDir, marker.StartedUtcTicks);
                List<RewatchFileEntry> current = ListFolder(saveDir, hash: false);
                var planStat = new Dictionary<string, RewatchFileEntry>(paths);
                for (int i = 0; i < current.Count; i++)
                    planStat[RewatchRestorePlan.Norm(current[i].Path)] = current[i];
                Dictionary<string, bool> planSame = CheckContent(marker.Files, current, trustBefore, check, null, null, null);
                RewatchRestorePlan plan = RewatchRestorePlan.Compute(marker.Files, current, trustBefore, SameFrom(planSame),
                    visitStartedUtcTicks: marker.StartedUtcTicks);
                outcome.Unchanged = plan.Unchanged.Count;
                outcome.BackupMissing = plan.BackupMissing.Count;
                outcome.StatOnly = plan.StatOnly;

                var pass = new PutBackPass(saveDir, pointDir, folder, listed, paths, budget);
                if (!pass.CheckCopies(plan.Restore) || !pass.Stage(plan.Restore))
                {
                    outcome.Problem = ProblemCareerCopyDamaged;
                    outcome.ProblemPath = RewatchRestorePlan.CareerFileName;
                    ParsekLog.Error(RewatchDecisions.Tag, "Return restore failed folder=" + folder
                        + " problem=" + outcome.Problem + "; nothing was changed, marker kept");
                    return outcome;
                }
                string career = plan.Restore.Find(RewatchRestorePlan.IsCareerFile);
                for (int i = 0; i < plan.Restore.Count; i++)
                    if (!string.Equals(plan.Restore[i], career, StringComparison.Ordinal))
                        pass.SwapIn(plan.Restore[i]);
                for (int i = 0; i < plan.Delete.Count; i++)
                    pass.Delete(plan.Delete[i]);
                for (int i = 0; i < plan.BackupMissing.Count; i++)
                    ParsekLog.Warn(RewatchDecisions.Tag, "listed backup gone during the visit path=" + plan.BackupMissing[i]);

                // Verify: every file copied back is checked again (against the copy, or an older
                // marker's digest); every other file is listed again and keeps its plan-time
                // answer only while its size and time did not move since. A copied-back file
                // that the size and time prefilter would vouch for (a copy and a rename keep the
                // time) is still checked: NeedsHash below is asked only for files not copied back.
                // The career file is still to come; a file already known as damaged or refused is
                // counted there, not here.
                var copiedBack = new HashSet<string>(plan.Restore, paths);
                List<RewatchFileEntry> after = ListFolder(saveDir, hash: false);
                var verifySame = new Dictionary<string, bool>(paths);
                for (int i = 0; i < after.Count; i++)
                {
                    RewatchFileEntry a = after[i];
                    string key = RewatchRestorePlan.Norm(a.Path);
                    RewatchFileEntry m;
                    if (!copiedBack.Contains(key) || !listed.TryGetValue(key, out m) || m.IsBackupName)
                        continue;
                    if (a.Size != m.Size || !pass.SwappedIn.Contains(key))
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
                Predicate<string> knownDifferent = p => pass.Damaged.Contains(p) || pass.Refused.Contains(p)
                    || (career != null && RewatchRestorePlan.IsCareerFile(p));
                verifyPlan.Restore.RemoveAll(knownDifferent);
                verifyPlan.Delete.RemoveAll(knownDifferent);
                bool restVerified = verifyPlan.Restore.Count == 0 && verifyPlan.Delete.Count == 0;
                if (career != null && (finishAnyway || (restVerified && pass.Refused.Count == 0)))
                    pass.SwapInCareer(career);
                bool careerBack = career == null || pass.SwappedIn.Contains(career);

                outcome.Restored = pass.SwappedIn.Count;
                outcome.Deleted = pass.DeletedCount;
                outcome.Damaged = pass.Damaged.Count;
                outcome.ProblemPath = pass.ProblemPath;
                outcome.ProblemHeld = pass.ProblemHeld;
                outcome.Verified = restVerified && careerBack && pass.Refused.Count == 0;
                outcome.HashedFiles = check.HashedFiles;
                outcome.HashedBytes = check.HashedBytes;
                outcome.ComparedFiles = check.ComparedFiles;
                outcome.ComparedBytes = check.ComparedBytes;
                ParsekLog.Info(RewatchDecisions.Tag, string.Format(ic,
                    "{0} folder={1} restored={2} deleted={3} unchanged={4} verified={5} statOnly={6} hashed={7} hashedBytes={8} compared={9} comparedBytes={10} ms={11} leftAlone={12} damaged={13} refused={14} waits={15}",
                    logPrefix ?? "Return restore", folder, outcome.Restored, outcome.Deleted, outcome.Unchanged,
                    outcome.Verified, outcome.StatOnly, check.HashedFiles, check.HashedBytes, check.ComparedFiles,
                    check.ComparedBytes, sw.ElapsedMilliseconds, outcome.LeftAlone, outcome.Damaged, pass.Refused.Count,
                    FileIOUtils.HeldFileBudget.MaxWaits - budget.WaitsLeft));
                if (outcome.LeftAlone > 0)
                    ParsekLog.Info(RewatchDecisions.Tag, string.Format(ic,
                        "restore left alone folder={0} files={1}: not in the return point and older than the visit, first={2}",
                        folder, outcome.LeftAlone, verifyPlan.FirstLeftAlone()));
                if (outcome.Restored + outcome.Deleted > 0)
                    ParsekLog.Verbose(RewatchDecisions.Tag, "restore first changed paths: " + plan.FirstChanged());
                if (!restVerified)
                    ParsekLog.Error(RewatchDecisions.Tag, string.Format(ic,
                        "Return restore re-digest mismatch folder={0} stillDifferent={1} first={2}; marker kept",
                        folder, verifyPlan.Restore.Count + verifyPlan.Delete.Count, verifyPlan.FirstChanged()));
                if (!outcome.Verified && !(finishAnyway && careerBack))
                {
                    outcome.Problem = pass.Refused.Count > 0 ? ProblemFilesRefused : "redigest-mismatch";
                    if (pass.Refused.Count > 0)
                        ParsekLog.Error(RewatchDecisions.Tag, string.Format(ic,
                            "Return restore failed folder={0} files that refused the change={1} first={2} held={3}: {4}; career file put back={5}, marker kept",
                            folder, pass.Refused.Count, pass.ProblemPath, pass.ProblemHeld, pass.ProblemText, careerBack));
                    return outcome;
                }
                if (!outcome.Verified)
                {
                    outcome.LeftBehind = pass.Refused.Count + verifyPlan.Restore.Count + verifyPlan.Delete.Count;
                    outcome.Ok = true;
                    ParsekLog.Warn(RewatchDecisions.Tag, string.Format(ic,
                        "Return restore finished without every file folder={0} leftBehind={1} first={2}; the career file is back",
                        folder, outcome.LeftBehind, pass.ProblemPath ?? verifyPlan.FirstChanged(1)));
                    return outcome;
                }

                marker.Phase = RewatchMarkerPhase.Restored;
                try
                {
                    FileIOUtils.RetryWhileHeld(last => WriteMarker(pointDir, marker), budget);
                }
                catch (Exception ex)
                {
                    // The save is back, but a marker left Restoring would put it back again later. A
                    // full disk refuses the write, not the delete, and a point with no marker is swept.
                    ParsekLog.Warn(RewatchDecisions.Tag, "Return restore: the finished marker could not be written folder=" + folder
                        + " " + ex.GetType().Name + ": " + ex.Message + "; the marker is deleted instead");
                    FileIOUtils.RetryWhileHeld(last => File.Delete(Path.Combine(pointDir, MarkerFileName)), budget);
                }
                // The save is back and the marker says so: a copy that cannot be deleted now
                // (another program holds one of its files) is swept at the next start.
                outcome.Ok = true;
                if (!discardOnSuccess)
                    return outcome;
                try
                {
                    string copy = Path.Combine(pointDir, CopyDirName);
                    if (Directory.Exists(copy))
                        DeleteTree(copy);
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
                outcome.ProblemHeld = FileIOUtils.IsHeldFile(ex);
                return outcome;
            }
            finally
            {
                DeleteStaging(saveDir);
            }
        }

        /// <summary>
        /// The file steps of one put-back, in the order <see cref="Restore"/> runs them. No step
        /// throws for one file: a damaged copy goes to <see cref="Damaged"/>, a file that refuses
        /// the change to <see cref="Refused"/>, and the pass goes on, so the next try has less to do.
        /// </summary>
        private sealed class PutBackPass
        {
            private readonly string saveDir;
            private readonly string copyDir;
            private readonly string stagingDir;
            private readonly string folder;
            private readonly Dictionary<string, RewatchFileEntry> listed;
            private readonly FileIOUtils.HeldFileBudget budget;
            internal readonly HashSet<string> Damaged;
            internal readonly HashSet<string> Refused;
            internal readonly HashSet<string> SwappedIn;
            internal int DeletedCount;
            internal string ProblemPath;
            internal bool ProblemHeld;
            internal string ProblemText;

            internal PutBackPass(string saveDir, string pointDir, string folder,
                Dictionary<string, RewatchFileEntry> listed, StringComparer paths, FileIOUtils.HeldFileBudget budget)
            {
                this.saveDir = saveDir;
                this.folder = folder;
                this.listed = listed;
                this.budget = budget;
                copyDir = Path.Combine(pointDir, CopyDirName);
                stagingDir = Path.Combine(saveDir, StagingRelativeDir);
                Damaged = new HashSet<string>(paths);
                Refused = new HashSet<string>(paths);
                SwappedIn = new HashSet<string>(paths);
            }

            /// <summary>Every needed copy exists with its recorded size. False when the career file's does not.</summary>
            internal bool CheckCopies(List<string> needed)
            {
                bool careerWhole = true;
                for (int i = 0; i < needed.Count; i++)
                {
                    try
                    {
                        CopyPathChecked(copyDir, listed[needed[i]]);
                    }
                    catch (RewatchCopyDamagedException ex)
                    {
                        careerWhole &= NoteDamaged(needed[i], ex.Message);
                    }
                }
                return careerWhole;
            }

            /// <summary>The needed files made ready in the staging folder. False when the career file's
            /// copy turns out not to be the career (its digest).</summary>
            internal bool Stage(List<string> needed)
            {
                bool careerWhole = true;
                for (int i = 0; i < needed.Count; i++)
                {
                    string key = needed[i];
                    if (Damaged.Contains(key))
                        continue;
                    RewatchFileEntry m = listed[key];
                    string staged = Path.Combine(stagingDir, key);
                    try
                    {
                        FileIOUtils.RetryWhileHeld(last =>
                        {
                            Directory.CreateDirectory(Path.GetDirectoryName(staged));
                            File.Copy(Path.Combine(copyDir, m.Path), staged, true);
                        }, budget);
                        FileIOUtils.ClearReadOnly(staged);
                        long size = new FileInfo(staged).Length;
                        if (size != m.Size)
                            throw new IOException(string.Format(ic, "staged size differs recorded={0} staged={1}", m.Size, size));
                        if (!string.IsNullOrEmpty(m.Sha1)
                            && !string.Equals(Sha1Of(staged), m.Sha1, StringComparison.OrdinalIgnoreCase))
                            careerWhole &= NoteDamaged(key, "return point copy differs from its recorded digest path=" + m.Path);
                    }
                    catch (Exception ex)
                    {
                        NoteRefused(key, ex);
                    }
                }
                return careerWhole;
            }

            internal void SwapIn(string key)
            {
                if (Damaged.Contains(key) || Refused.Contains(key))
                    return;
                string dst = Path.Combine(saveDir, key);
                try
                {
                    FileIOUtils.RetryWhileHeld(last =>
                    {
                        FileIOUtils.ClearReadOnly(dst);
                        // Asks quietly whether the file is free; the last try swaps whatever the answer.
                        if (!last && File.Exists(dst))
                            using (new FileStream(dst, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) { }
                        FileIOUtils.SafeMove(Path.Combine(stagingDir, key), dst, RewatchDecisions.Tag);
                    }, budget);
                    SwappedIn.Add(key);
                }
                catch (Exception ex)
                {
                    NoteRefused(key, ex);
                }
            }

            /// <summary>The last step: the career file, read back against its copy once it is in.</summary>
            internal void SwapInCareer(string key)
            {
                SwapIn(key);
                if (!SwappedIn.Contains(key))
                    return;
                bool same = false;
                try
                {
                    FileIOUtils.RetryWhileHeld(last => same = FilesEqual(Path.Combine(saveDir, key),
                        Path.Combine(copyDir, listed[key].Path)), budget);
                    if (!same)
                        throw new IOException("the career file does not read back as its copy");
                }
                catch (Exception ex)
                {
                    SwappedIn.Remove(key);
                    NoteRefused(key, ex);
                }
            }

            internal void Delete(string key)
            {
                string p = Path.Combine(saveDir, key);
                try
                {
                    FileIOUtils.RetryWhileHeld(last =>
                    {
                        FileIOUtils.ClearReadOnly(p);
                        if (File.Exists(p))
                            File.Delete(p);
                    }, budget);
                    DeletedCount++;
                }
                catch (Exception ex)
                {
                    NoteRefused(key, ex);
                }
            }

            private bool NoteDamaged(string key, string message)
            {
                Damaged.Add(key);
                ParsekLog.Warn(RewatchDecisions.Tag, message + " folder=" + folder + "; "
                    + (RewatchRestorePlan.IsCareerFile(key) ? "the career file cannot be put back"
                        : "this file stays as it is, the rest is put back"));
                return !RewatchRestorePlan.IsCareerFile(key);
            }

            private void NoteRefused(string key, Exception ex)
            {
                Refused.Add(key);
                if (ProblemPath != null)
                    return;
                ProblemPath = key;
                ProblemHeld = FileIOUtils.IsHeldFile(ex);
                ProblemText = ex.GetType().Name + ": " + ex.Message;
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
