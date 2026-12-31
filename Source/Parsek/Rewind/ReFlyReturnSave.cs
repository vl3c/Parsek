using System;
using System.IO;
using System.Runtime.CompilerServices;

namespace Parsek
{
    /// <summary>
    /// The game as it was when a Re-Fly was clicked (todo REFLY-FAILED-KEEPS-THE-OLD-WORLD).
    /// <see cref="RewindInvoker.StartInvoke"/> saves it to a file of its own in the save folder's
    /// root before it loads the rewind point. A Re-Fly that fails after that load leaves the game
    /// in the rewind point's world, and the flight's own first save has then already written that
    /// world to persistent.sfs, so this file is what the game goes back to
    /// (<see cref="RewindInvoker.ReturnToGameBeforeReFly"/>).
    ///
    /// <para>The name carries the Re-Fly staging prefix, so a file a crash leaves behind goes with
    /// the cold-load sweep (<see cref="ParsekScenario.SweepStaleParsekTempSaves"/>), and as a save
    /// in the root it keeps the recording files it names. It is deleted when the Re-Fly did not
    /// start or was put back.</para>
    ///
    /// <para>Once the Re-Fly has started it moves to <c>Parsek/ReFlyReturn/&lt;session&gt;.sfs</c>
    /// (<see cref="KeepForRestart"/>), out of stock's Load list, for as long as that session lives:
    /// the running game of a Restart is the cancelled attempt's, so a Restart takes this file back
    /// (<see cref="TakeBackForRestart"/>) and goes to it when it fails. The name is the only link.
    /// <see cref="SweepKept"/> deletes it at the first load without that session, or outside flight,
    /// where the player can change the career in ways the kept game does not know.</para>
    /// </summary>
    internal static class ReFlyReturnSave
    {
        private const string Tag = "Rewind";
        private const string FileSuffix = "_return";

        /// <summary>Test seam: when non-null, replaces the stock save (file name in, result out).</summary>
        internal static Func<string, string> SaveGameForTesting;

        private static string filePath;
        private static bool returnAsked;

        /// <summary>The file of the Re-Fly that is starting, or null.</summary>
        internal static string FilePath => filePath;

        /// <summary>True once that Re-Fly has failed after its load and the file is still there to go back to.</summary>
        internal static bool ReturnAsked => returnAsked;

        internal static string FileNameFor(string sessionId)
        {
            return ParsekScenario.StaleReFlyTempSavePrefix + sessionId + FileSuffix;
        }

        /// <summary>
        /// Saves the running game. False when no file was written: the Re-Fly goes on without one,
        /// and a failure after its load then stays in the rewind point's world.
        /// </summary>
        internal static bool Write(string sessionId)
        {
            filePath = null;
            returnAsked = false;
            string name = FileNameFor(sessionId);
            string path = null;
            try
            {
                path = RecordingPaths.ResolveSaveScopedPath(name + ".sfs");
                string saved = SaveGameForTesting != null ? SaveGameForTesting(name) : SaveGameCore(name);
                if (!string.IsNullOrEmpty(saved) && !string.IsNullOrEmpty(path) && File.Exists(path))
                {
                    filePath = path;
                    ParsekLog.Info(Tag, $"Game before the Re-Fly saved: file='{name}.sfs' " +
                        $"bytes={new FileInfo(path).Length.ToString(System.Globalization.CultureInfo.InvariantCulture)}");
                    return true;
                }
                ParsekLog.Warn(Tag, $"Game before the Re-Fly not saved: KSP wrote no '{name}.sfs'; a Re-Fly that " +
                    "fails after its load will stay at the separation");
            }
            catch (Exception ex)
            {
                ParsekLog.Warn(Tag, $"Game before the Re-Fly not saved: {ex.GetType().Name}: {ex.Message}; a Re-Fly " +
                    "that fails after its load will stay at the separation");
            }
            DeleteFiles(path);
            return false;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static string SaveGameCore(string name)
        {
            return GamePersistence.SaveGame(name, HighLogic.SaveFolder, SaveMode.OVERWRITE);
        }

        /// <summary>The Re-Fly failed after its load. True when there is a game to go back to.</summary>
        internal static bool AskForReturn()
        {
            returnAsked = filePath != null;
            return returnAsked;
        }

        /// <summary>The Re-Fly has started: keeps its file for a Restart of that session.</summary>
        internal static void KeepForRestart(string sessionId)
        {
            string path = filePath;
            if (path == null)
                return;
            string kept = KeptPathFor(sessionId);
            if (kept == null || !MoveFiles(path, kept, "kept for a Restart"))
            {
                Drop("the Re-Fly started and the file could not be kept");
                return;
            }
            filePath = null;
            returnAsked = false;
        }

        /// <summary>
        /// A Restart cancels session <paramref name="sessionId"/>: its kept file is again the one to
        /// go back to. False when that session has none; a failed Restart then stays at the separation.
        /// </summary>
        internal static bool TakeBackForRestart(string sessionId)
        {
            Drop("a Restart takes the kept one");
            string kept = KeptPathFor(sessionId);
            if (kept == null || !File.Exists(kept))
            {
                ParsekLog.Info(Tag, $"No game from before the Re-Fly kept for sess={sessionId ?? "<no-id>"}; a Restart " +
                    "that fails will stay at the separation");
                return false;
            }
            string path = RecordingPaths.ResolveSaveScopedPath(FileNameFor(sessionId) + ".sfs");
            if (path == null || !MoveFiles(kept, path, "taken back for the Restart"))
                return false;
            filePath = path;
            return true;
        }

        /// <summary>
        /// Deletes every kept file but that of the live session, or all of them when
        /// <paramref name="liveSessionId"/> is null. Returns the number of games deleted.
        /// </summary>
        internal static int SweepKept(string liveSessionId)
        {
            int deleted = 0;
            try
            {
                string dir = KeptDirectory();
                if (dir == null || !Directory.Exists(dir))
                    return 0;
                foreach (string file in Directory.GetFiles(dir, "*.sfs"))
                {
                    if (liveSessionId != null
                        && string.Equals(Path.GetFileNameWithoutExtension(file), liveSessionId, StringComparison.Ordinal))
                        continue;
                    DeleteFiles(file);
                    deleted++;
                }
            }
            catch (Exception ex)
            {
                ParsekLog.Warn(Tag, $"Games kept for a Restart not swept: {ex.GetType().Name}: {ex.Message}");
            }
            if (deleted > 0)
                ParsekLog.Info(Tag, "Games kept for a Restart swept: deleted=" +
                    deleted.ToString(System.Globalization.CultureInfo.InvariantCulture) +
                    $" liveSess={liveSessionId ?? "<none>"}");
            return deleted;
        }

        private static string KeptDirectory()
        {
            // The root of the save folder is where any save-scoped file of the root lies.
            string inRoot = RecordingPaths.ResolveSaveScopedPath("persistent.sfs");
            return inRoot == null ? null : RecordingPaths.ReFlyReturnDirectory(Path.GetDirectoryName(inRoot));
        }

        private static string KeptPathFor(string sessionId)
        {
            string dir = RecordingPaths.ValidateRecordingId(sessionId) ? KeptDirectory() : null;
            return dir == null ? null : Path.Combine(dir, sessionId + ".sfs");
        }

        // A rename within the save folder: a full disk does not stop it. The load menu entry
        // follows on its own; losing it loses nothing of the game.
        private static bool MoveFiles(string from, string to, string what)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(to));
                DeleteFiles(to);
                File.Move(from, to);
            }
            catch (Exception ex)
            {
                ParsekLog.Warn(Tag, $"Game before the Re-Fly not {what}: {ex.GetType().Name}: {ex.Message}");
                return false;
            }
            try
            {
                string meta = Path.ChangeExtension(from, FileIOUtils.LoadMetaExtension);
                if (File.Exists(meta))
                    File.Move(meta, Path.ChangeExtension(to, FileIOUtils.LoadMetaExtension));
            }
            catch (Exception ex)
            {
                ParsekLog.Warn(Tag, $"Load menu entry of the game before the Re-Fly not moved: {ex.GetType().Name}: {ex.Message}");
            }
            ParsekLog.Info(Tag, $"Game before the Re-Fly {what}: file='{Path.GetFileName(to)}'");
            return true;
        }

        /// <summary>Deletes the file of a Re-Fly that did not start. No-op without one.</summary>
        internal static void Drop(string reason)
        {
            string path = filePath;
            filePath = null;
            returnAsked = false;
            if (path == null)
                return;
            ParsekLog.Verbose(Tag, $"Game before the Re-Fly dropped: {reason}");
            DeleteFiles(path);
        }

        /// <summary>
        /// Writes the saved game over persistent.sfs, which the Space Center loads next. False when
        /// the file could not be read or persistent.sfs could not be replaced (persistent.sfs is
        /// then as it was). The saved file is deleted either way.
        /// </summary>
        internal static bool PutBackAsPersistent()
        {
            string path = filePath;
            filePath = null;
            returnAsked = false;
            if (path == null)
                return false;
            bool written = false;
            try
            {
                string persistent = RecordingPaths.ResolveSaveScopedPath("persistent.sfs");
                byte[] game = File.ReadAllBytes(path);
                FileIOUtils.RetryWhileHeld(
                    last => FileIOUtils.SafeWriteBytes(game, persistent, Tag), new FileIOUtils.HeldFileBudget());
                written = true;
                CopyLoadMeta(path, persistent);
                ParsekLog.Info(Tag, $"Game before the Re-Fly put back as persistent.sfs: file='{Path.GetFileName(path)}'");
            }
            catch (Exception ex)
            {
                ParsekLog.Warn(Tag, $"Game before the Re-Fly {(written ? "put back, but its load menu entry was not" : "not put back")}: " +
                    $"{ex.GetType().Name}: {ex.Message}");
            }
            DeleteFiles(path);
            return written;
        }

        private static void CopyLoadMeta(string fromSave, string toSave)
        {
            string from = Path.ChangeExtension(fromSave, FileIOUtils.LoadMetaExtension);
            if (File.Exists(from))
                File.Copy(from, Path.ChangeExtension(toSave, FileIOUtils.LoadMetaExtension), overwrite: true);
        }

        private static void DeleteFiles(string path)
        {
            if (string.IsNullOrEmpty(path))
                return;
            foreach (string file in new[] { path, Path.ChangeExtension(path, FileIOUtils.LoadMetaExtension) })
            {
                try
                {
                    if (File.Exists(file))
                        File.Delete(file);
                }
                catch (Exception ex)
                {
                    ParsekLog.Warn(Tag, $"Could not delete '{Path.GetFileName(file)}': {ex.GetType().Name}: {ex.Message}; " +
                        "the next cold load sweeps it");
                }
            }
        }

        internal static void ResetForTesting()
        {
            filePath = null;
            returnAsked = false;
            SaveGameForTesting = null;
        }
    }
}
