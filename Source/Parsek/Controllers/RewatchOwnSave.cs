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
            return folder + " (before rewatch " + startedLocal.ToString("yyyy-MM-dd HHmm", ic) + ")";
        }

        internal static string NameFor(string folder, long startedUtcTicks)
        {
            long t = Math.Max(DateTime.MinValue.Ticks, Math.Min(DateTime.MaxValue.Ticks, startedUtcTicks));
            return NameFor(folder, new DateTime(t, DateTimeKind.Utc).ToLocalTime());
        }

        /// <summary>
        /// Moves the copy beside <paramref name="saveDir"/> (which need not exist) and deletes the
        /// emptied return point. Returns the new save's name, or null with the copy still in the
        /// return point: its career file is missing or damaged, there is no saves folder, or the
        /// disk refused. The caller has recorded the skip before, so a start after a crash
        /// anywhere in here comes back to finish it and never restores. Never throws.
        /// </summary>
        internal static string TryKeep(string saveDir, string pointDir, RewatchMarker marker)
        {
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
                    Duplicate(copy, unfinished, Path.Combine(saves, name));
                    duplicated = true;
                }
                ParsekLog.Info(Tag, "recovery: the copy is a save of its own folder=" + folder + " save=" + name
                    + " files=" + marker.Files.FindAll(f => !f.IsBackupName).Count.ToString(ic) + " duplicated=" + duplicated);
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
        private static void Duplicate(string copy, string unfinished, string target)
        {
            List<RewatchFileEntry> files = RewatchReturnPoint.ListFolder(copy, hash: false);
            files.Sort((a, b) => RewatchRestorePlan.IsCareerFile(a.Path).CompareTo(RewatchRestorePlan.IsCareerFile(b.Path)));
            try
            {
                for (int i = 0; i < files.Count; i++)
                {
                    string dst = Path.Combine(unfinished, files[i].Path);
                    Step("duplicate:" + files[i].Path);
                    Directory.CreateDirectory(Path.GetDirectoryName(dst));
                    File.Copy(Path.Combine(copy, files[i].Path), dst, true);
                    FileIOUtils.TryFlushFileToDisk(dst, Tag);
                }
                for (int i = 0; i < files.Count; i++)
                    if (!RewatchReturnPoint.FilesEqual(Path.Combine(copy, files[i].Path), Path.Combine(unfinished, files[i].Path)))
                        throw new IOException("the duplicate differs path=" + files[i].Path);
                Step("rename-duplicate");
                Directory.Move(unfinished, target);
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
