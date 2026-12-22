using System.Collections.Generic;

namespace Parsek.TestCommands
{
    /// <summary>
    /// Pure decision + payload for the <c>FlushAndQuit</c> verb (P5.8). If a game is
    /// loaded the addon forces a "persistent"-slot save so committed data is durable,
    /// THEN quits deferred one frame (the quit is scheduled only after the response +
    /// journal DONE are flushed). It deliberately does NOT auto-commit an in-flight
    /// uncommitted recorder (a bare quit from flight never persisted one); the
    /// orchestrator sends <c>CommitTree</c> first to keep it. Kept pure so the
    /// should-save gate + payload shape are xUnit-covered without Unity.
    /// </summary>
    internal static class TestCommandFlushAndQuit
    {
        /// <summary>
        /// True when a game save should be forced: a game is loaded AND a save folder is
        /// resolved. With no game loaded (menu quit) there is nothing to save.
        ///
        /// <para><paramref name="suppressAfterBatchRestore"/> (from
        /// <see cref="ShouldSuppressSaveAfterBatchRestore"/>) suppresses the save outright.
        /// An in-game test batch reverts the campaign's persistent.sfs to its batch-start
        /// bytes at teardown; while that revert is still the intended FINAL state of the
        /// file, saving the LIVE game over it would write back whatever in-memory state the
        /// batch left behind. A NON-batch FlushAndQuit still saves normally.</para>
        /// </summary>
        internal static bool ShouldSave(
            bool gameLoaded, bool saveFolderPresent, bool suppressAfterBatchRestore = false)
            => gameLoaded && saveFolderPresent && !suppressAfterBatchRestore;

        /// <summary>
        /// Whether a batch-baseline restore still owns the file this flush would write.
        /// BOTH halves must hold:
        /// <list type="number">
        ///   <item><description>the latch is armed - a batch restore committed and nothing
        ///   state-mutating has run since (the caller clears it on a game load, a main-menu
        ///   transition, or any mutating seam verb);</description></item>
        ///   <item><description>the restore targeted the SAME save folder this flush would
        ///   write. A restore of campaign A must never suppress a flush into campaign B -
        ///   nothing restored B, so suppressing there would simply lose its save.</description></item>
        /// </list>
        /// A null / empty folder on either side fails the comparison, so an unresolvable
        /// context never suppresses (fail-safe: save as before). Ordinal comparison - KSP
        /// save folders are path segments, and a case-fold would be a different, wrong
        /// equality on a case-sensitive filesystem.
        /// </summary>
        internal static bool ShouldSuppressSaveAfterBatchRestore(
            bool batchBaselineRestoreLatched, string restoredSaveFolder, string currentSaveFolder)
        {
            if (!batchBaselineRestoreLatched)
                return false;
            if (string.IsNullOrEmpty(restoredSaveFolder) || string.IsNullOrEmpty(currentSaveFolder))
                return false;
            return string.Equals(
                restoredSaveFolder, currentSaveFolder, System.StringComparison.Ordinal);
        }

        internal static List<KeyValuePair<string, string>> BuildPayload(bool saved)
            => new List<KeyValuePair<string, string>>
            {
                new KeyValuePair<string, string>("saved", saved ? "true" : "false"),
            };

        // ----- Shared boot (harness/run.py --shared-boot) -----
        // The one optional argument, "stay", lets the harness fly several lanes in one KSP
        // process. Only the harness's own closing commands carry it; no spec may.

        internal const string Verb = "FlushAndQuit";
        internal const string StayArgKey = "stay";

        /// <summary>Terminal ERROR when the main menu never settled inside the budget.</summary>
        internal const string BoundaryTimeoutReason = "flushandquit-menu-timeout";

        /// <summary>Terminal REJECTED for a value other than <c>flush</c> / <c>menu</c>.</summary>
        internal const string StayInvalidReason = "stay-invalid";

        /// <summary>Budget of the menu return: an unloading career plus the menu scene.</summary>
        internal const double BoundaryBudgetSeconds = 120.0;

        /// <summary>Parse the <c>stay</c> argument. Absent (null) is the ordinary quit; an
        /// unknown or empty value is refused, so a typo can never turn into a quit or a stay.</summary>
        internal static bool TryParseStay(string raw, out FlushStayMode mode)
        {
            mode = FlushStayMode.Quit;
            if (raw == null) return true;
            switch (raw)
            {
                case "flush": mode = FlushStayMode.Flush; return true;
                case "menu": mode = FlushStayMode.Menu; return true;
                default: return false;
            }
        }

        /// <summary>
        /// Whether the command channel was re-staged since the last read, so the read cursor
        /// must go back to the start of the file. Armed only by a completed menu return; the
        /// harness then truncates the four channel files for the next lane, which shows as a
        /// command file shorter than what was already read.
        /// </summary>
        internal static bool ChannelRestarted(bool armed, long fileLength, long readOffset)
            => armed && fileLength < readOffset;

        internal static List<KeyValuePair<string, string>> BuildMenuPayload()
            => new List<KeyValuePair<string, string>>
            {
                new KeyValuePair<string, string>("scene", "MAINMENU"),
            };
    }

    /// <summary>What <c>FlushAndQuit</c> does after its save.</summary>
    internal enum FlushStayMode
    {
        /// <summary>No <c>stay</c> argument: save, then quit the process.</summary>
        Quit,

        /// <summary><c>stay=flush</c>: the same save, and the process stays where it is.</summary>
        Flush,

        /// <summary><c>stay=menu</c>: no save; unload to the main menu and take the next
        /// lane's command channel.</summary>
        Menu,
    }
}
