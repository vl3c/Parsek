using System;
using System.IO;

namespace Parsek
{
    /// <summary>
    /// The running rewatch's hold on its return point (design-mission-rewatch.md 6.4): a file in it
    /// kept open without sharing for as long as this game owns the point. A second KSP on the same
    /// install would else read the marker as an unfinished visit and put the save back under the
    /// first one, whose next save would then stay as the career. The system lets go of the file
    /// when the game ends, however it ends. Windows only: elsewhere nothing refuses the open and
    /// everything is as without the lock.
    /// </summary>
    internal static class RewatchInUseLock
    {
        internal const string FileName = "in-use.lock";
        private const string Tag = RewatchDecisions.Tag;

        private static FileStream held;
        private static string heldDir;

        /// <summary>Best effort: a rewatch without the lock runs as before it existed.</summary>
        internal static void Take(string pointDir)
        {
            if (held != null)
                Release(heldDir);
            try
            {
                held = new FileStream(Path.Combine(pointDir, FileName), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
                heldDir = Path.GetFullPath(pointDir);
            }
            catch (Exception ex)
            {
                ParsekLog.Warn(Tag, "the return point's lock could not be taken " + ex.GetType().Name + ": " + ex.Message);
            }
        }

        /// <summary>Lets go of <paramref name="pointDir"/>, before anything deletes or moves it.</summary>
        internal static void Release(string pointDir)
        {
            if (!IsOwn(pointDir))
                return;
            held.Dispose();
            held = null;
            heldDir = null;
        }

        internal static void ResetForTesting()
        {
            if (held != null)
                Release(heldDir);
        }

        // The session and the main menu's pass spell the same folder differently (KSP's root path has a `..`).
        private static bool IsOwn(string pointDir)
        {
            return held != null && string.Equals(Path.GetFullPath(pointDir), heldDir, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// Another program has the lock open: the game that made this return point still runs. Only
        /// a sharing violation counts, after the usual tries, so a scanner's short look or a
        /// read-only folder does not.
        /// </summary>
        internal static bool IsHeldByAnotherGame(string pointDir)
        {
            string path = Path.Combine(pointDir, FileName);
            if (IsOwn(pointDir) || !File.Exists(path))
                return false;
            try
            {
                FileIOUtils.RetryWhileHeld(last => new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None).Dispose(),
                    new FileIOUtils.HeldFileBudget());
                return false;
            }
            catch (Exception ex)
            {
                return FileIOUtils.IsSharingViolation(ex as IOException);
            }
        }
    }
}
