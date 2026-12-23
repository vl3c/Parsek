using System;
using System.Collections.Generic;

namespace Parsek
{
    /// <summary>
    /// Whether this session records the facts only a race reads: which tools a flight used, and what
    /// happened to a vessel outside its recording (multiplayer design 7.12, plan R3E-06). The capture
    /// sites are ordinary Parsek code and ask <see cref="Armed"/>, so a single-player save records
    /// none of them and no base module names the race.
    ///
    /// <para>The race host arms it once a race save is loaded and Parsek runs in it; the save-scoped
    /// reset of every Cold load disarms it.</para>
    ///
    /// <para>It also keeps the two halves of the test-tools mark (plan R3E-08): which of Parsek's
    /// test tools is live in this process, whatever save is loaded, and whether one was live or ran
    /// in the loaded race save (<see cref="TestToolingUsed"/>). A tool can go live before the save
    /// loads (the command seam does at boot), so the arm marks the save with what is live then.</para>
    /// </summary>
    internal static class FactCapture
    {
        internal const string Tag = "FactCapture";

        /// <summary>The names of the test tools: the detail of a <c>TestTooling</c> use.</summary>
        internal const string CommandSeamTool = "command-seam";
        internal const string TestRunnerTool = "in-game-tests";
        internal const string AutorunTool = "autorun";

        /// <summary>False until <see cref="ArmForLoadedSave"/> says otherwise, its only writer.</summary>
        internal static bool Armed { get; private set; }

        /// <summary>
        /// Parsek's test tooling was live or ran in the loaded race save (the standing's key
        /// <c>testTooling</c>). It describes the save, never one flight: a flight reads
        /// <see cref="LiveTestTooling"/>.
        /// </summary>
        internal static bool TestToolingUsed { get; private set; }

        // The test tools live in this process. No load ends one: the seam stays armed until the game
        // quits, and a batch runs on across the scene loads its own tests make. No initializers:
        // this type has no static constructor, so nothing can be on before the first load.
        private static bool commandSeamArmed;
        private static string batchTool;
        private static Func<bool> batchStillRunning;

        /// <summary>
        /// Sets the switch for the save now loaded. Safe to repeat: only a change is logged. An arm
        /// marks the save when a test tool is live.
        /// </summary>
        internal static void ArmForLoadedSave(bool raceSave, string reason)
        {
            if (Armed == raceSave)
                return;
            Armed = raceSave;
            ParsekLog.Info(Tag, (raceSave ? "Armed" : "Disarmed") + ": reason=" + (reason ?? "unspecified"));
            if (!raceSave)
                return;
            List<string> live = LiveTestTooling();
            if (live != null)
                NoteTestTooling(string.Join(",", live));
        }

        /// <summary>
        /// Marks the loaded race save as one test tooling ran in. Nothing outside a race save; only
        /// the first mark is logged.
        /// </summary>
        internal static void NoteTestTooling(string what)
        {
            if (!Armed || TestToolingUsed)
                return;
            TestToolingUsed = true;
            ParsekLog.Info(Tag, "Test tooling ran in this save: first=" + (what ?? "unspecified"));
        }

        /// <summary>Forgets the save's test-tooling mark (the save-scoped reset). What is live stays
        /// live, so the arm that follows the reset marks the save again.</summary>
        internal static void ForgetTestToolingUsed()
        {
            TestToolingUsed = false;
        }

        /// <summary>The command seam is armed, from now until the game quits.</summary>
        internal static void NoteCommandSeamArmed()
        {
            commandSeamArmed = true;
            NoteTestTooling(CommandSeamTool);
        }

        /// <summary>
        /// A batch of in-game tests starts. It is live while <paramref name="stillRunning"/> answers
        /// true: asked, not told, because a batch whose host scene is unloaded never reaches its end.
        /// </summary>
        internal static void NoteTestBatchStarted(string tool, Func<bool> stillRunning)
        {
            batchTool = tool;
            batchStillRunning = stillRunning;
            NoteTestTooling(tool);
        }

        /// <summary>
        /// The test tools live now, which a recording that starts now carries from its start (design
        /// 7.12); null when there is none.
        /// </summary>
        internal static List<string> LiveTestTooling()
        {
            if (batchStillRunning != null && !batchStillRunning())
            {
                batchTool = null;
                batchStillRunning = null;
            }
            if (!commandSeamArmed && batchStillRunning == null)
                return null;
            var live = new List<string>();
            if (commandSeamArmed)
                live.Add(CommandSeamTool);
            if (batchStillRunning != null)
                live.Add(batchTool);
            return live;
        }

        /// <summary>Everything but the switch, which a test sets through
        /// <see cref="ArmForLoadedSave"/> as the loads do.</summary>
        internal static void ResetForTesting()
        {
            commandSeamArmed = false;
            batchTool = null;
            batchStillRunning = null;
            TestToolingUsed = false;
        }
    }
}
