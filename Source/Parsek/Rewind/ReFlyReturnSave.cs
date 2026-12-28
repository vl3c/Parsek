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
    /// in the root it keeps the recording files it names. It is deleted once the Re-Fly has
    /// started, did not start, or was put back.</para>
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

        /// <summary>Deletes the file of a Re-Fly that started, or did not start. No-op without one.</summary>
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
