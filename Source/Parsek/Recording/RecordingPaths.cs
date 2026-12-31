using System;
using System.IO;

namespace Parsek
{
    internal enum RecordingIdValidationLogContext
    {
        Production,
        Test,
    }

    internal static class RecordingPaths
    {
        internal static string BuildTrajectoryRelativePath(string recordingId)
        {
            return Path.Combine("Parsek", "Recordings", $"{recordingId}.prec");
        }

        /// <summary>
        /// Relative path to the optional pipeline-annotation sidecar
        /// <c>Parsek/Recordings/&lt;id&gt;.pann</c> (design doc §17.3.1).
        /// Reuses <see cref="ValidateRecordingId"/> so a malformed id (path
        /// traversal, invalid filename chars) cannot escape the recordings
        /// subdir; returns <c>null</c> on validation failure.
        /// </summary>
        internal static string BuildAnnotationsRelativePath(string recordingId)
        {
            if (!ValidateRecordingId(recordingId))
                return null;
            return Path.Combine("Parsek", "Recordings", $"{recordingId}.pann");
        }

        internal static string BuildVesselSnapshotRelativePath(string recordingId)
        {
            return Path.Combine("Parsek", "Recordings", $"{recordingId}_vessel.craft");
        }

        internal static string BuildGhostSnapshotRelativePath(string recordingId)
        {
            return Path.Combine("Parsek", "Recordings", $"{recordingId}_ghost.craft");
        }

        internal static string BuildReadableTrajectoryMirrorRelativePath(string recordingId)
        {
            return Path.Combine("Parsek", "Recordings", $"{recordingId}.prec.txt");
        }

        internal static string BuildReadableVesselSnapshotMirrorRelativePath(string recordingId)
        {
            return Path.Combine("Parsek", "Recordings", $"{recordingId}_vessel.craft.txt");
        }

        internal static string BuildReadableGhostSnapshotMirrorRelativePath(string recordingId)
        {
            return Path.Combine("Parsek", "Recordings", $"{recordingId}_ghost.craft.txt");
        }

        /// <summary>
        /// Test seam: when set, supplies the save root that
        /// <see cref="ResolveSaveScopedPath"/> and <see cref="ResolveGameStateDirectory"/>
        /// would otherwise read from <c>KSPUtil.ApplicationRootPath</c> +
        /// <c>HighLogic.SaveFolder</c>, which throw outside Unity. Null in the game; set and
        /// cleared by the tests that drive real file I/O against a temp directory.
        /// </summary>
        internal static string SaveRootOverrideForTesting;

        internal static string ResolveSaveScopedPath(string relativePath)
        {
            string overrideRoot = SaveRootOverrideForTesting;
            if (!string.IsNullOrEmpty(overrideRoot) && !string.IsNullOrEmpty(relativePath))
                return Path.GetFullPath(Path.Combine(overrideRoot, relativePath));

            if (!TryGetSaveContext(
                    "ResolveSaveScopedPath",
                    "resolve-save-scoped-missing-context",
                    relativePath,
                    out string root,
                    out string saveFolder))
                return null;

            try
            {
                return Path.GetFullPath(Path.Combine(root, "saves", saveFolder, relativePath));
            }
            catch (Exception ex)
            {
                ParsekLog.Error("Paths",
                    $"ResolveSaveScopedPath failed: saveFolder='{saveFolder}' " +
                    $"relativePath='{FormatPathContext(relativePath)}' " +
                    $"ex={ex.GetType().Name}:{ex.Message}");
                return null;
            }
        }

        internal static string EnsureRecordingsDirectory()
        {
            // Test seam (null in the game): the sidecar writer resolves its file paths
            // through ResolveSaveScopedPath, which already honours the override, so the
            // directory it ensures must come from the same root or a headless
            // SaveRecordingFiles could never reach the write.
            string overrideRoot = SaveRootOverrideForTesting;
            if (!string.IsNullOrEmpty(overrideRoot))
            {
                try
                {
                    string overrideDir = Path.GetFullPath(
                        Path.Combine(overrideRoot, Path.Combine("Parsek", "Recordings")));
                    Directory.CreateDirectory(overrideDir);
                    return overrideDir;
                }
                catch (Exception ex)
                {
                    ParsekLog.Error("Paths",
                        $"EnsureRecordingsDirectory failed for test save root override " +
                        $"ex={ex.GetType().Name}:{ex.Message}");
                    return null;
                }
            }

            if (!TryGetSaveContext(
                    "EnsureRecordingsDirectory",
                    "ensure-recordings-missing-context",
                    null,
                    out string root,
                    out string saveFolder,
                    allowNullRelativePath: true,
                    warnOnMissingContext: true))
                return null;

            return EnsureSaveScopedDirectory(
                root,
                saveFolder,
                "EnsureRecordingsDirectory",
                Path.Combine("Parsek", "Recordings"),
                "recordings");
        }

        internal static string BuildLedgerRelativePath()
        {
            return Path.Combine("Parsek", "GameState", "ledger.pgld");
        }

        internal static string BuildMilestonesRelativePath()
        {
            return Path.Combine("Parsek", "GameState", "milestones.pgsm");
        }

        internal static string BuildRewindSaveRelativePath(string saveFileName)
        {
            return Path.Combine("Parsek", "Saves", saveFileName + ".sfs");
        }

        /// <summary>
        /// The stored Rewind-to-Launch save for a base name (design-recorder-format-step.md
        /// 8.3): <c>Parsek/Saves/&lt;name&gt;.sfs.gz</c> when it exists, else
        /// <c>Parsek/Saves/&lt;name&gt;.sfs</c> when it exists, else null (also for an empty
        /// name or no save context). Every reader of a launch save resolves through this.
        /// </summary>
        internal static string ResolveRewindSavePath(string saveFileName)
        {
            if (string.IsNullOrEmpty(saveFileName))
                return null;
            string plainPath = ResolveSaveScopedPath(BuildRewindSaveRelativePath(saveFileName));
            return RewindFileContainer.ResolveExisting(plainPath);
        }

        /// <summary>
        /// Relative path to the <c>Parsek/RewindPoints/&lt;rpId&gt;.sfs</c>
        /// quicksave file for a given <see cref="RewindPoint"/> id. Input is
        /// validated through <see cref="ValidateRecordingId"/> to reject path
        /// traversal and invalid filename characters; returns <c>null</c> on
        /// validation failure (and the validator logs a Warn).
        /// </summary>
        internal static string BuildRewindPointRelativePath(string rewindPointId)
        {
            if (!ValidateRecordingId(rewindPointId))
                return null;
            return Path.Combine(RewindPointsSubdir, rewindPointId + ".sfs");
        }

        internal const string RewindPointsSubdir = "Parsek/RewindPoints";

        /// <summary>
        /// Where the lost switch link repair keeps its copies of the save files
        /// (<c>LostSwitchLinkRepair.BackUpSaveFolder</c>), relative to the save folder. Under
        /// <c>Parsek/</c> so stock's Load list, which lists only the top-level saves, does not
        /// show them; <see cref="ParsekFileCollector"/> still reads them as referrers.
        /// </summary>
        internal const string SwitchLinkRepairBackupsSubdir = "Parsek/Backups/pre-switch-link-repair";

        /// <summary>Pure: the absolute backup folder of the lost switch link repair for
        /// <paramref name="saveDir"/>; null for a null or empty save folder.</summary>
        internal static string SwitchLinkRepairBackupDirectory(string saveDir)
        {
            if (string.IsNullOrEmpty(saveDir))
                return null;
            return Path.Combine(Path.Combine(Path.Combine(saveDir, "Parsek"), "Backups"), "pre-switch-link-repair");
        }

        /// <summary>
        /// Pure: where the game as it was before a running Re-Fly is kept (<c>ReFlyReturnSave</c>),
        /// for <paramref name="saveDir"/>; null for a null or empty save folder. Under <c>Parsek/</c>
        /// so stock's Load list does not show it; <see cref="ParsekFileCollector"/> still reads it
        /// as a referrer, because the game can go back to it.
        /// </summary>
        internal static string ReFlyReturnDirectory(string saveDir)
        {
            if (string.IsNullOrEmpty(saveDir))
                return null;
            return Path.Combine(Path.Combine(saveDir, "Parsek"), "ReFlyReturn");
        }

        /// <summary>
        /// The stored quicksave of a Re-Fly point (design-recorder-format-step.md 8.6.2): the
        /// record keeps the logical <c>Parsek/RewindPoints/&lt;rpId&gt;.sfs</c> name, and the
        /// file on disk is <c>&lt;rpId&gt;.sfs.gz</c> when it exists, else <c>&lt;rpId&gt;.sfs</c>
        /// when it exists, else null (also for a point with no quicksave name or no save
        /// context). Every reader of a point's file resolves through this. It takes the
        /// record's quicksave name, not the point: a RewindPoint reference here pulls
        /// RecordingPaths and its callers into the architecture type knot.
        /// </summary>
        internal static string ResolveRewindPointQuicksavePath(string quicksaveFilename)
        {
            if (string.IsNullOrEmpty(quicksaveFilename))
                return null;
            return RewindFileContainer.ResolveExisting(ResolveSaveScopedPath(quicksaveFilename));
        }

        /// <summary>
        /// Ensures <c>saves/&lt;save&gt;/Parsek/RewindPoints/</c> exists; returns
        /// the absolute directory path or <c>null</c> if the KSP root or current
        /// save folder cannot be resolved.
        /// </summary>
        internal static string EnsureRewindPointsDirectory()
        {
            if (!TryGetSaveContext(
                    "EnsureRewindPointsDirectory",
                    "ensure-rewindpoints-missing-context",
                    null,
                    out string root,
                    out string saveFolder,
                    allowNullRelativePath: true,
                    warnOnMissingContext: true))
                return null;

            return EnsureSaveScopedDirectory(
                root,
                saveFolder,
                "EnsureRewindPointsDirectory",
                Path.Combine("Parsek", "RewindPoints"),
                "rewind points");
        }

        internal static string EnsureRewindSavesDirectory()
        {
            if (!TryGetSaveContext(
                    "EnsureRewindSavesDirectory",
                    "ensure-rewindsaves-missing-context",
                    null,
                    out string root,
                    out string saveFolder,
                    allowNullRelativePath: true,
                    warnOnMissingContext: true))
                return null;

            return EnsureSaveScopedDirectory(
                root,
                saveFolder,
                "EnsureRewindSavesDirectory",
                Path.Combine("Parsek", "Saves"),
                "rewind saves");
        }

        internal static string BuildGameStateEventsRelativePath()
        {
            return Path.Combine("Parsek", "GameState", "events.pgse");
        }

        internal static string BuildBaselineRelativePath(double ut)
        {
            return Path.Combine("Parsek", "GameState",
                $"baseline_{ut.ToString("R", System.Globalization.CultureInfo.InvariantCulture)}.pgsb");
        }

        internal static string EnsureGameStateDirectory()
        {
            // Test seam (null in the game): the game-state writers resolve their file paths
            // through ResolveSaveScopedPath, which honours the override, so the directory they
            // ensure must come from the same root.
            string overrideRoot = SaveRootOverrideForTesting;
            if (!string.IsNullOrEmpty(overrideRoot))
            {
                string overrideDir = Path.GetFullPath(Path.Combine(overrideRoot, "Parsek", "GameState"));
                Directory.CreateDirectory(overrideDir);
                return overrideDir;
            }

            if (!TryGetSaveContext(
                    "EnsureGameStateDirectory",
                    "ensure-gamestate-missing-context",
                    null,
                    out string root,
                    out string saveFolder,
                    allowNullRelativePath: true,
                    warnOnMissingContext: true))
                return null;

            return EnsureSaveScopedDirectory(
                root,
                saveFolder,
                "EnsureGameStateDirectory",
                Path.Combine("Parsek", "GameState"),
                "game state");
        }

        internal static string ResolveGameStateDirectory()
        {
            string overrideRoot = SaveRootOverrideForTesting;
            if (!string.IsNullOrEmpty(overrideRoot))
                return Path.GetFullPath(Path.Combine(overrideRoot, "Parsek", "GameState"));

            if (!TryGetSaveContext(
                    "ResolveGameStateDirectory",
                    "resolve-gamestate-missing-context",
                    null,
                    out string root,
                    out string saveFolder,
                    allowNullRelativePath: true))
                return null;

            try
            {
                return Path.GetFullPath(Path.Combine(root, "saves", saveFolder, "Parsek", "GameState"));
            }
            catch (Exception ex)
            {
                ParsekLog.Error("Paths",
                    $"ResolveGameStateDirectory failed: saveFolder='{saveFolder}' " +
                    $"ex={ex.GetType().Name}:{ex.Message}");
                return null;
            }
        }

        /// <summary>
        /// The current save's folder, <c>&lt;KSP root&gt;/saves/&lt;save&gt;</c>, as a full path;
        /// <see cref="SaveRootOverrideForTesting"/> wins when set. Null without a save
        /// context (logged Verbose, rate limited) or when the path cannot be built (logged
        /// Error).
        /// </summary>
        internal static string ResolveSaveRoot()
        {
            string overrideRoot = SaveRootOverrideForTesting;
            if (!string.IsNullOrEmpty(overrideRoot))
                return Path.GetFullPath(overrideRoot);

            if (!TryGetSaveContext(
                    "ResolveSaveRoot",
                    "resolve-save-root-missing-context",
                    null,
                    out string root,
                    out string saveFolder,
                    allowNullRelativePath: true))
                return null;

            try
            {
                return Path.GetFullPath(Path.Combine(root, "saves", saveFolder));
            }
            catch (Exception ex)
            {
                ParsekLog.Error("Paths",
                    $"ResolveSaveRoot failed: saveFolder='{saveFolder}' " +
                    $"ex={ex.GetType().Name}:{ex.Message}");
                return null;
            }
        }

        internal static bool ValidateRecordingId(
            string id,
            RecordingIdValidationLogContext logContext = RecordingIdValidationLogContext.Production)
        {
            // The character set is SafeFileId's fixed one, never the running platform's, so an
            // id is accepted or refused the same way on every operating system.
            switch (SafeFileId.Check(id))
            {
                case SafeFileIdVerdict.Ok:
                    return true;
                case SafeFileIdVerdict.NullOrEmpty:
                    LogRecordingIdValidationFailure(
                        "Recording id validation failed: id is null or empty",
                        logContext);
                    return false;
                case SafeFileIdVerdict.PathSequence:
                    LogRecordingIdValidationFailure(
                        $"Recording id validation failed for '{id}': contains invalid path sequence",
                        logContext);
                    return false;
                case SafeFileIdVerdict.InvalidChar:
                default:
                    LogRecordingIdValidationFailure(
                        $"Recording id validation failed for '{id}': contains invalid file-name char",
                        logContext);
                    return false;
            }
        }

        private static void LogRecordingIdValidationFailure(
            string message,
            RecordingIdValidationLogContext logContext)
        {
            if (logContext == RecordingIdValidationLogContext.Test)
            {
                ParsekLog.Verbose("Paths", message);
                return;
            }

            ParsekLog.Warn("Paths", message);
        }

        private static bool TryGetSaveContext(
            string operation,
            string rateLimitKey,
            string relativePath,
            out string root,
            out string saveFolder,
            bool allowNullRelativePath = false,
            bool warnOnMissingContext = false)
        {
            string rootError = null;
            string saveError = null;
            try { root = KSPUtil.ApplicationRootPath ?? ""; }
            catch (Exception ex)
            {
                root = "";
                rootError = ex.GetType().Name + ":" + ex.Message;
            }

            try { saveFolder = HighLogic.SaveFolder ?? ""; }
            catch (Exception ex)
            {
                saveFolder = "";
                saveError = ex.GetType().Name + ":" + ex.Message;
            }

            bool rootSet = !string.IsNullOrEmpty(root);
            bool saveSet = !string.IsNullOrEmpty(saveFolder);
            bool relativeSet = allowNullRelativePath
                ? relativePath == null || !string.IsNullOrEmpty(relativePath)
                : !string.IsNullOrEmpty(relativePath);
            if (rootSet && saveSet && relativeSet)
                return true;

            string message =
                $"{operation} missing context: rootSet={rootSet}, saveSet={saveSet}, " +
                $"relativeSet={relativeSet}, saveFolder='{FormatPathContext(saveFolder)}', " +
                $"relativePath='{FormatPathContext(relativePath)}'" +
                (string.IsNullOrEmpty(rootError) ? "" : $" rootError={rootError}") +
                (string.IsNullOrEmpty(saveError) ? "" : $" saveError={saveError}");
            if (warnOnMissingContext)
                ParsekLog.WarnRateLimited("Paths", rateLimitKey, message, 5.0);
            else
                ParsekLog.VerboseRateLimited("Paths", rateLimitKey, message, 5.0);
            return false;
        }

        private static string EnsureSaveScopedDirectory(
            string root,
            string saveFolder,
            string operation,
            string relativeDirectory,
            string label)
        {
            try
            {
                string dir = Path.GetFullPath(Path.Combine(root, "saves", saveFolder, relativeDirectory));
                if (!Directory.Exists(dir))
                {
                    Directory.CreateDirectory(dir);
                    ParsekLog.Info("Paths", $"Created {label} directory '{dir}'");
                }
                return dir;
            }
            catch (Exception ex)
            {
                ParsekLog.Error("Paths",
                    $"{operation} failed: saveFolder='{FormatPathContext(saveFolder)}' " +
                    $"relativePath='{FormatPathContext(relativeDirectory)}' " +
                    $"ex={ex.GetType().Name}:{ex.Message}");
                return null;
            }
        }

        private static string FormatPathContext(string value)
        {
            return string.IsNullOrEmpty(value) ? "<null>" : value;
        }
    }
}
