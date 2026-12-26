using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

namespace Parsek
{
    /// <summary>
    /// The return point's copy as a save of its own (design-mission-rewatch.md 6.4): when the save
    /// folder holds newer play, or cannot be put back, the copy is moved beside it as
    /// <c>&lt;save&gt; (before rewatch &lt;date time&gt;)</c>, where KSP's Load list shows it. The
    /// copy is the complete folder of one moment, and nothing in it names the save folder. Nothing
    /// is ever overwritten: the name is a free one, and the copy leaves the return point only by
    /// one rename, or after its duplicate was compared with it.
    /// <para>Also the other way round (<see cref="KeepReplaced"/>): the put-back of an older build's
    /// marker, whose files cannot say that nobody played on, first duplicates the save folder as
    /// <c>&lt;save&gt; (after rewatch &lt;date time&gt;)</c>.</para>
    /// </summary>
    internal static class RewatchOwnSave
    {
        private const string Tag = RewatchDecisions.Tag;
        private static readonly CultureInfo ic = CultureInfo.InvariantCulture;
        /// <summary>A half-made duplicate's suffix: not a save yet, deleted by the next try.</summary>
        internal const string UnfinishedSuffix = ".unfinished";

        /// <summary>Test seam: called with a step's name before it runs (null in the game); a throw is that step's failure.</summary>
        internal static Action<string> StepForTesting;

        internal static void ResetForTesting()
        {
            StepForTesting = null;
        }

        /// <summary>Pure: the new save's name, with the visit's start on the player's own clock.</summary>
        internal static string NameFor(string folder, DateTime startedLocal)
        {
            return NameFor(folder, "before", startedLocal);
        }

        internal static string NameFor(string folder, long startedUtcTicks)
        {
            return NameFor(folder, "before", ToLocal(startedUtcTicks));
        }

        private static string NameFor(string folder, string side, DateTime startedLocal)
        {
            return folder + " (" + side + " rewatch " + startedLocal.ToString("yyyy-MM-dd HHmm", ic) + ")";
        }

        private static DateTime ToLocal(long startedUtcTicks)
        {
            long t = Math.Max(DateTime.MinValue.Ticks, Math.Min(DateTime.MaxValue.Ticks, startedUtcTicks));
            return new DateTime(t, DateTimeKind.Utc).ToLocalTime();
        }

        /// <summary>
        /// Moves the copy beside <paramref name="saveDir"/> (which need not exist) and deletes the
        /// emptied return point. Returns the new save's name, or null with the copy still in the
        /// return point: its career file is missing or damaged, there is no saves folder, or the
        /// disk refused. The caller has recorded the skip before, so a start after a crash
        /// anywhere in here comes back to finish it and never restores. <paramref name="missing"/>
        /// names, for the player, the listed files the copy no longer holds whole; null when none.
        /// Never throws.
        /// </summary>
        internal static string TryKeep(string saveDir, string pointDir, RewatchMarker marker, out string missing)
        {
            missing = null;
            string folder = Path.GetFileName(pointDir);
            try
            {
                string copy = Path.Combine(pointDir, RewatchReturnPoint.CopyDirName);
                string saves = Path.GetDirectoryName(Path.GetFullPath(saveDir).TrimEnd('\\', '/'));
                string problem = !Directory.Exists(saves) ? "no-saves-folder" : CareerProblem(copy, marker);
                if (problem != null)
                {
                    ParsekLog.Warn(Tag, "recovery: the copy cannot be a save of its own folder=" + folder + " reason=" + problem);
                    return null;
                }
                List<string> gaps = MissingFiles(copy, marker);
                missing = MissingText(gaps);
                if (gaps.Count > 0)
                    ParsekLog.Warn(Tag, "recovery: the copy misses files folder=" + folder + " missing=" + gaps.Count.ToString(ic)
                        + " first=" + string.Join(",", gaps.GetRange(0, Math.Min(5, gaps.Count)).ToArray()));
                string wanted = NameFor(Path.GetFileName(saveDir), marker.StartedUtcTicks);
                string name = wanted;
                // A crash inside an earlier duplicate left half of one.
                string unfinished = Path.Combine(saves, wanted + UnfinishedSuffix);
                DeleteUnfinished(unfinished);
                // A crash between a finished duplicate and the original's deletion left both.
                bool made = IsSameSave(copy, Path.Combine(saves, wanted));
                for (int n = 2; !made && Exists(Path.Combine(saves, name)); n++)
                    name = wanted + " " + n.ToString(ic);
                bool duplicated = made;
                if (!made && !TryRename(copy, Path.Combine(saves, name)))
                {
                    string at = null;
                    Duplicate(copy, unfinished, Path.Combine(saves, name), ref at);
                    duplicated = true;
                }
                ParsekLog.Info(Tag, "recovery: the copy is a save of its own folder=" + folder + " save=" + name
                    + " files=" + (marker.Files.FindAll(f => !f.IsBackupName).Count - gaps.Count).ToString(ic) + " duplicated=" + duplicated
                    + " missing=" + gaps.Count.ToString(ic));
                Finish(pointDir, marker, duplicated);
                return name;
            }
            catch (Exception ex)
            {
                ParsekLog.Warn(Tag, "recovery: the copy could not become a save of its own folder=" + folder + " "
                    + ex.GetType().Name + ": " + ex.Message);
                return null;
            }
        }

        // ------------------------------------------------------------------ what an older marker's put-back replaces

        /// <summary>
        /// The save that already holds what the save folder holds now: an earlier try of the same
        /// put-back made it and was then refused. Its career file must be the folder's, byte for
        /// byte: any play since writes another one. Null when there is none. Throws on a file
        /// that is held.
        /// </summary>
        internal static string FindReplaced(string saveDir, RewatchMarker marker)
        {
            string career = Path.Combine(saveDir, RewatchRestorePlan.CareerFileName);
            string found = null;
            if (!File.Exists(career))
                return null;
            EachReplacedName(saveDir, marker, (name, path) =>
            {
                string its = Path.Combine(path, RewatchRestorePlan.CareerFileName);
                if (File.Exists(its))
                    FileIOUtils.RetryWhileHeld(last => found = RewatchReturnPoint.FilesEqual(career, its) ? name : null,
                        new FileIOUtils.HeldFileBudget());
                return found != null;
            });
            return found;
        }

        /// <summary>
        /// Duplicates the whole save folder beside itself before the put-back of a marker that
        /// cannot say whether the save was played on (<see cref="RewatchCareerWorld.ByDates"/>). Returns
        /// the new save's name, or null with nothing made and nothing changed;
        /// <paramref name="problemPath"/> is then the file that refused. Never throws.
        /// </summary>
        internal static string KeepReplaced(string saveDir, RewatchMarker marker, out string problemPath, out bool held)
        {
            problemPath = null;
            held = false;
            string folder = Path.GetFileName(saveDir);
            try
            {
                string saves = Path.GetDirectoryName(Path.GetFullPath(saveDir).TrimEnd('\\', '/'));
                string unfinished = Path.Combine(saves, NameFor(folder, "after", ToLocal(marker.StartedUtcTicks)) + UnfinishedSuffix);
                DeleteUnfinished(unfinished);
                string free = EachReplacedName(saveDir, marker, (name, path) => false);
                int files = Duplicate(saveDir, unfinished, Path.Combine(saves, free), ref problemPath);
                ParsekLog.Info(Tag, "recovery: the world the put-back replaces is kept as a save folder=" + folder + " save=" + free
                    + " files=" + files.ToString(ic));
                return free;
            }
            catch (Exception ex)
            {
                held = FileIOUtils.IsHeldFile(ex);
                ParsekLog.Warn(Tag, "recovery: the world the put-back replaces could not be kept folder=" + folder + " file="
                    + (problemPath ?? "-") + " " + ex.GetType().Name + ": " + ex.Message + "; nothing is put back over it");
                return null;
            }
        }

        // Each taken name in turn until `stop` says so; the first free one.
        private static string EachReplacedName(string saveDir, RewatchMarker marker, Func<string, string, bool> stop)
        {
            string saves = Path.GetDirectoryName(Path.GetFullPath(saveDir).TrimEnd('\\', '/'));
            string wanted = NameFor(Path.GetFileName(saveDir), "after", ToLocal(marker.StartedUtcTicks));
            string name = wanted;
            for (int n = 2; Exists(Path.Combine(saves, name)) && !stop(name, Path.Combine(saves, name)); n++)
                name = wanted + " " + n.ToString(ic);
            return name;
        }

        // ------------------------------------------------------------------ the steps

        // The listed files whose copy is gone or has another size, sorted.
        private static List<string> MissingFiles(string copy, RewatchMarker marker)
        {
            var gaps = new List<string>();
            foreach (RewatchFileEntry f in marker.Files)
            {
                if (f.IsBackupName)
                    continue;
                var there = new FileInfo(Path.Combine(copy, f.Path));
                if (!there.Exists || there.Length != f.Size)
                    gaps.Add(f.Path);
            }
            gaps.Sort(StringComparer.OrdinalIgnoreCase);
            return gaps;
        }

        private static string MissingText(List<string> gaps)
        {
            if (gaps.Count == 0)
                return null;
            return gaps[0] + (gaps.Count == 1 ? "" : " and " + (gaps.Count - 1).ToString(ic) + " more file" + (gaps.Count == 2 ? "" : "s"));
        }

        private static bool Exists(string path)
        {
            return Directory.Exists(path) || File.Exists(path);
        }

        private static void Step(string name)
        {
            StepForTesting?.Invoke(name);
        }

        // Null when the copy's career file is whole: the one file without which it is no save.
        private static string CareerProblem(string copy, RewatchMarker marker)
        {
            RewatchFileEntry career = marker.Files.Find(f => RewatchRestorePlan.IsCareerFile(f.Path));
            if (career == null)
                return "no-career-file";
            try
            {
                string path = RewatchReturnPoint.CopyPathChecked(copy, career);
                string digest = null;
                if (!string.IsNullOrEmpty(career.Sha1))
                    FileIOUtils.RetryWhileHeld(last => digest = RewatchReturnPoint.Sha1Of(path), new FileIOUtils.HeldFileBudget());
                return digest == null || string.Equals(digest, career.Sha1, StringComparison.OrdinalIgnoreCase)
                    ? null : "career-copy-damaged";
            }
            catch (RewatchCopyDamagedException)
            {
                return "career-copy-damaged";
            }
        }

        private static bool TryRename(string copy, string target)
        {
            try
            {
                Step("rename");
                Directory.Move(copy, target);
                return true;
            }
            catch (Exception ex)
            {
                // `saves` on another drive, or another program inside the copy: a duplicate does it.
                ParsekLog.Info(Tag, "recovery: the copy cannot be renamed into the saves folder " + ex.GetType().Name + ": "
                    + ex.Message + "; it is duplicated instead");
                return false;
            }
        }

        // The career file goes last, so a cut never leaves something that looks like a save.
        // `at` names the file it works on, for the caller's message. Returns the number of files.
        private static int Duplicate(string copy, string unfinished, string target, ref string at)
        {
            var budget = new FileIOUtils.HeldFileBudget();
            List<RewatchFileEntry> files = RewatchReturnPoint.ListFolder(copy, hash: false);
            files.Sort((a, b) => RewatchRestorePlan.IsCareerFile(a.Path).CompareTo(RewatchRestorePlan.IsCareerFile(b.Path)));
            try
            {
                for (int i = 0; i < files.Count; i++)
                {
                    string src = Path.Combine(copy, files[i].Path), dst = Path.Combine(unfinished, files[i].Path);
                    at = files[i].Path;
                    Step("duplicate:" + files[i].Path);
                    Directory.CreateDirectory(Path.GetDirectoryName(dst));
                    FileIOUtils.RetryWhileHeld(last => File.Copy(src, dst, true), budget);
                    // A half-made duplicate must be deletable.
                    FileIOUtils.ClearReadOnly(dst);
                    FileIOUtils.TryFlushFileToDisk(dst, Tag);
                }
                for (int i = 0; i < files.Count; i++)
                {
                    string src = Path.Combine(copy, files[i].Path), dst = Path.Combine(unfinished, files[i].Path);
                    at = files[i].Path;
                    bool same = false;
                    FileIOUtils.RetryWhileHeld(last => same = RewatchReturnPoint.FilesEqual(src, dst), budget);
                    if (!same)
                        throw new IOException("the duplicate differs path=" + files[i].Path);
                }
                at = null;
                // Windows renames no folder while another program (a virus scanner) reads one of its new files.
                FileIOUtils.RetryWhileHeld(last =>
                {
                    Step("rename-duplicate");
                    Directory.Move(unfinished, target);
                }, budget);
                return files.Count;
            }
            catch (Exception)
            {
                DeleteUnfinished(unfinished);
                throw;
            }
        }

        private static void DeleteUnfinished(string path)
        {
            try
            {
                if (Directory.Exists(path))
                    Directory.Delete(path, true);
            }
            catch (Exception ex)
            {
                ParsekLog.Warn(Tag, "recovery: a half-made duplicate stays " + ex.GetType().Name + ": " + ex.Message);
            }
        }

        // Every file of the copy is in the save with its size, and the career files are equal.
        private static bool IsSameSave(string copy, string save)
        {
            if (!Directory.Exists(save))
                return false;
            foreach (RewatchFileEntry f in RewatchReturnPoint.ListFolder(copy, hash: false))
            {
                var there = new FileInfo(Path.Combine(save, f.Path));
                if (!there.Exists || there.Length != f.Size || (RewatchRestorePlan.IsCareerFile(f.Path)
                    && !RewatchReturnPoint.FilesEqual(Path.Combine(copy, f.Path), there.FullName)))
                    return false;
            }
            return true;
        }

        // The copy lives in the saves folder now. A duplicated one is still here too: phase Restored
        // first, which every build only sweeps, so a refused deletion makes no second save later.
        private static void Finish(string pointDir, RewatchMarker marker, bool duplicated)
        {
            try
            {
                Step("mark");
                if (duplicated)
                {
                    marker.Phase = RewatchMarkerPhase.Restored;
                    RewatchReturnPoint.WriteMarker(pointDir, marker);
                }
                Step("discard");
            }
            catch (Exception ex)
            {
                ParsekLog.Warn(Tag, "recovery: the finished return point could not be marked " + ex.GetType().Name + ": " + ex.Message);
            }
            RewatchReturnPoint.Discard(pointDir, "kept-as-own-save");
        }
    }
}
