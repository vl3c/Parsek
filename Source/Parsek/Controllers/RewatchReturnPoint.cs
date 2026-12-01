using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;

namespace Parsek
{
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

        internal static bool MarkerExists(string root, string folder)
        {
            return File.Exists(Path.Combine(PointDirFor(root, folder), MarkerFileName));
        }

        // ------------------------------------------------------------------ marker I/O

        internal static void WriteMarker(string pointDir, RewatchMarker marker)
        {
            Directory.CreateDirectory(pointDir);
            string path = Path.Combine(pointDir, MarkerFileName);
            string tmp = path + ".tmp";
            var root = new ConfigNode();
            root.AddNode(marker.ToNode());
            if (File.Exists(tmp))
                File.Delete(tmp);
            root.Save(tmp);
            if (File.Exists(path))
                File.Delete(path);
            File.Move(tmp, path);
        }

        internal static RewatchMarker ReadMarker(string pointDir)
        {
            string path = Path.Combine(pointDir, MarkerFileName);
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

        // ------------------------------------------------------------------ prepare (5.2 steps 3-4)

        internal struct CopyStats
        {
            internal int Files;
            internal long Bytes;
            internal string Digest;
        }

        /// <summary>
        /// Copies <paramref name="saveDir"/> into <c>pointDir/copy/</c> (every file but the
        /// contents of <c>Backup/</c>, whose names are only listed) and returns the listing with
        /// each file's SHA-1. Throws on an I/O failure (the caller discards the partial copy).
        /// </summary>
        internal static List<RewatchFileEntry> CopyFolder(string saveDir, string pointDir, out CopyStats stats)
        {
            stats = default(CopyStats);
            List<RewatchFileEntry> listing = ListFolder(saveDir, hash: true);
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
                marker.Files.Clear();
                WriteMarker(pointDir, marker);
                string saved = entrySave != null ? entrySave() : null;
                if (entrySave != null && string.IsNullOrEmpty(saved))
                {
                    Discard(pointDir, "entry-save-failed");
                    return "entry-save-failed";
                }
                CopyStats stats;
                List<RewatchFileEntry> listing = CopyFolder(saveDir, pointDir, out stats);
                marker.Files.AddRange(listing);
                marker.Phase = RewatchMarkerPhase.Ready;
                WriteMarker(pointDir, marker);
                sw.Stop();
                ParsekLog.Info(RewatchDecisions.Tag, string.Format(ic,
                    "Return point saved folder={0} files={1} bytes={2} ms={3} digest={4}",
                    marker.SaveFolder ?? "(none)", stats.Files, stats.Bytes, sw.ElapsedMilliseconds, stats.Digest));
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
            /// <summary>Listed files the size and time prefilter vouched for (not hashed).</summary>
            internal int StatOnly;
            internal int HashedFiles;
            internal long HashedBytes;
            internal string Problem;
        }

        /// <summary>
        /// 6.2 over a marker that is Ready or Restoring: phase Restoring; list the folder by
        /// size and last write time, hash only the files the size and time prefilter cannot
        /// vouch for (<see cref="RewatchRestorePlan.NeedsHash"/>), compare with the marker
        /// (<see cref="RewatchRestorePlan.Compute(IList{RewatchFileEntry}, IList{RewatchFileEntry}, long)"/>);
        /// copy back what is missing or differs, delete what the marker does not list (a listed
        /// <c>Backup/</c> name that is gone is a Warn only); verify: every file copied back is
        /// hashed again, every other file listed again by size and time (and hashed when the
        /// prefilter does not vouch for it and it changed since the plan); on a clean verify
        /// phase Restored, then (with <paramref name="discardOnSuccess"/>) the copy and the
        /// marker are deleted, else the caller deletes them later. A mismatch after the restore
        /// keeps the marker for the next start's recovery. <paramref name="logPrefix"/> heads the
        /// one summary line (<c>Return restore</c>, or the recovery's own).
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
            try
            {
                marker.Phase = RewatchMarkerPhase.Restoring;
                WriteMarker(pointDir, marker);

                long trustBefore = RewatchRestorePlan.StatTrustBefore(marker.StartedUtcTicks);
                var listed = new Dictionary<string, RewatchFileEntry>(StringComparer.OrdinalIgnoreCase);
                for (int i = 0; i < marker.Files.Count; i++)
                    if (marker.Files[i] != null && !string.IsNullOrEmpty(marker.Files[i].Path))
                        listed[RewatchRestorePlan.Norm(marker.Files[i].Path)] = marker.Files[i];
                int hashedFiles = 0;
                long hashedBytes = 0;
                List<RewatchFileEntry> current = ListFolder(saveDir, hash: false);
                var planStat = new Dictionary<string, RewatchFileEntry>(StringComparer.OrdinalIgnoreCase);
                for (int i = 0; i < current.Count; i++)
                {
                    RewatchFileEntry c = current[i];
                    string key = RewatchRestorePlan.Norm(c.Path);
                    planStat[key] = c;
                    RewatchFileEntry m;
                    if (listed.TryGetValue(key, out m) && RewatchRestorePlan.NeedsHash(m, c, trustBefore))
                    {
                        c.Sha1 = Sha1Of(Path.Combine(saveDir, c.Path));
                        hashedFiles++;
                        hashedBytes += c.Size;
                    }
                }
                RewatchRestorePlan plan = RewatchRestorePlan.Compute(marker.Files, current, trustBefore);
                string copyDir = Path.Combine(pointDir, CopyDirName);
                for (int i = 0; i < plan.Restore.Count; i++)
                {
                    string src = Path.Combine(copyDir, plan.Restore[i]);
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

                // Verify: what was copied back is hashed again; the rest is listed again and
                // keeps its plan-time hash only while its size and time did not move since.
                var copiedBack = new HashSet<string>(plan.Restore, StringComparer.OrdinalIgnoreCase);
                List<RewatchFileEntry> after = ListFolder(saveDir, hash: false);
                for (int i = 0; i < after.Count; i++)
                {
                    RewatchFileEntry a = after[i];
                    string key = RewatchRestorePlan.Norm(a.Path);
                    RewatchFileEntry m;
                    if (!listed.TryGetValue(key, out m) || m.IsBackupName)
                        continue;
                    RewatchFileEntry before;
                    bool copied = copiedBack.Contains(key);
                    if (!copied && !RewatchRestorePlan.NeedsHash(m, a, trustBefore))
                        continue;
                    if (!copied && planStat.TryGetValue(key, out before) && before.Sha1 != null
                        && before.Size == a.Size && before.MTimeUtcTicks == a.MTimeUtcTicks)
                    {
                        a.Sha1 = before.Sha1;
                        continue;
                    }
                    a.Sha1 = Sha1Of(Path.Combine(saveDir, a.Path));
                    hashedFiles++;
                    hashedBytes += a.Size;
                }
                RewatchRestorePlan check = RewatchRestorePlan.Compute(marker.Files, after, trustBefore);
                outcome.Verified = check.Restore.Count == 0 && check.Delete.Count == 0;
                outcome.StatOnly = plan.StatOnly;
                outcome.HashedFiles = hashedFiles;
                outcome.HashedBytes = hashedBytes;
                ParsekLog.Info(RewatchDecisions.Tag, string.Format(ic,
                    "{0} folder={1} restored={2} deleted={3} unchanged={4} verified={5} statOnly={6} hashed={7} hashedBytes={8} ms={9}",
                    logPrefix ?? "Return restore", folder, outcome.Restored, outcome.Deleted, outcome.Unchanged,
                    outcome.Verified, outcome.StatOnly, hashedFiles, hashedBytes, sw.ElapsedMilliseconds));
                if (outcome.Restored + outcome.Deleted > 0)
                    ParsekLog.Verbose(RewatchDecisions.Tag, "restore first changed paths: " + plan.FirstChanged());
                if (!outcome.Verified)
                {
                    ParsekLog.Error(RewatchDecisions.Tag, string.Format(ic,
                        "Return restore re-digest mismatch folder={0} stillDifferent={1} first={2}; marker kept",
                        folder, check.Restore.Count + check.Delete.Count, check.FirstChanged()));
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
                string copy = Path.Combine(pointDir, CopyDirName);
                if (Directory.Exists(copy))
                    Directory.Delete(copy, true);
                Discard(pointDir, "restored");
                outcome.Ok = true;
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
