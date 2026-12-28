using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek.TestCommands
{
    /// <summary>What a <c>KrashPractice</c> step does.</summary>
    internal enum KrashPracticeOp
    {
        Start = 0,
        Restart,
        End,
        Over,
    }

    /// <summary>What one poll of a pending <c>KrashPractice</c> step does.</summary>
    internal enum KrashPracticePollAction
    {
        NotYet = 0,
        PressLaunch,
        CloseResults,
        Ok,
        ReturnedToMenu,
        Timeout,
    }

    /// <summary>
    /// Pure half of the automation-only <c>KrashPractice</c> verb: a KRASH practice flight
    /// (<see cref="KrashPractice"/>) started, restarted and ended by the calls KRASH's own buttons
    /// make, reached by name (read from KRASH 0.5.34.2; no reference to the mod).
    /// <para><b>Grammar.</b> <c>cmd=KrashPractice op=start|restart|end|over</c>. Two-phase.</para>
    /// <para><c>op=start</c>, in an editor with a ship: opens KRASH's window (its toolbar button),
    /// lets it draw, which prices the ship and picks the launch site, then makes its Start
    /// simulation button's calls. OK once the practice flies: FLIGHT, the vessel unpacked, KRASH's
    /// flag set in the loaded game.</para>
    /// <para><c>op=restart</c>, in a practice: the pause window's Restart Simulation. OK once the
    /// NEW flight scene's vessel is unpacked, the practice still running.</para>
    /// <para><c>op=end</c>, in a practice: the pause window's Terminate Simulation; the results
    /// window it shows is closed as the player would. OK once the editor is back with no practice
    /// running and stood long enough for KRASH to take its price.</para>
    /// <para><c>op=over</c>, in any scene: OK once the loaded game has no practice running and the
    /// scene stood still. For a start of the game on a practice left running, which KRASH ends by
    /// itself with a reload the moment the Space Center is there.</para>
    /// <para>Every OK carries <c>op= scene= running= parsekOff= ut= funds=</c> (<c>funds=n/a</c>
    /// outside a career), logged as <c>krashpractice complete:</c>. REJECTED for a bad op, no
    /// KRASH, a KRASH of another shape, the wrong scene, no ship, a practice that does or does not
    /// run. ERROR for a call that threw, the main menu and the budget.</para>
    /// </summary>
    internal static class TestCommandKrashPractice
    {
        internal const string Verb = "KrashPractice";
        internal const string OpKey = "op";

        /// <summary>One or two scene loads with a save each; unmeasured (never flown).</summary>
        internal const double BudgetSeconds = 240.0;

        /// <summary>Frames KRASH's window is drawn before Start simulation is pressed.</summary>
        internal const int WindowFrames = 30;

        /// <summary>Frames the results window stays up before it is closed.</summary>
        internal const int ResultsFrames = 30;

        /// <summary>Frames the settled scene must hold; after <c>op=end</c> KRASH takes its price
        /// in the first of them.</summary>
        internal const int SettleFrames = 120;

        internal const string OpArgMissingReason = "krashpractice-op-arg-missing";
        internal const string OpArgInvalidReason = "krashpractice-op-arg-invalid";
        internal const string NotInstalledReason = "krashpractice-not-installed";
        internal const string ShapeUnknownReason = "krashpractice-shape-unknown";
        internal const string WrongSceneReason = "krashpractice-wrong-scene";
        internal const string NoShipReason = "krashpractice-no-ship";
        internal const string AlreadyRunningReason = "krashpractice-already-running";
        internal const string NotRunningReason = "krashpractice-not-running";

        // Literal, in order: hlib's KRASHPRACTICE_REASONS mirrors this array
        // (KrashPracticeSourceSyncTests).
        internal static readonly string[] Reasons =
        {
            "krashpractice-op-arg-missing", "krashpractice-op-arg-invalid",
            "krashpractice-not-installed", "krashpractice-shape-unknown",
            "krashpractice-wrong-scene", "krashpractice-no-ship",
            "krashpractice-already-running", "krashpractice-not-running",
        };

        internal const string ThrewReason = "krashpractice-threw";
        internal const string ReturnedToMenuReason = "krashpractice-returned-to-menu";
        internal const string TimeoutReason = "krashpractice-timeout";

        // Literal, in order: hlib's KRASHPRACTICE_ERROR_REASONS mirrors this array.
        internal static readonly string[] ErrorReasons =
        {
            "krashpractice-threw", "krashpractice-returned-to-menu", "krashpractice-timeout",
        };

        /// <summary>Parses the op; null on success or the refusal reason.</summary>
        internal static string ParseOp(string raw, out KrashPracticeOp op)
        {
            op = KrashPracticeOp.Start;
            if (string.IsNullOrEmpty(raw)) return OpArgMissingReason;
            switch (raw)
            {
                case "start": op = KrashPracticeOp.Start; return null;
                case "restart": op = KrashPracticeOp.Restart; return null;
                case "end": op = KrashPracticeOp.End; return null;
                case "over": op = KrashPracticeOp.Over; return null;
                default: return OpArgInvalidReason;
            }
        }

        internal static string Token(KrashPracticeOp op)
        {
            switch (op)
            {
                case KrashPracticeOp.Restart: return "restart";
                case KrashPracticeOp.End: return "end";
                case KrashPracticeOp.Over: return "over";
                default: return "start";
            }
        }

        /// <summary>Pure: whether the op can begin here; null, or the refusal reason.</summary>
        internal static string DecideGate(KrashPracticeOp op, TestCommandScene scene, bool running, int editorParts)
        {
            if (op == KrashPracticeOp.Over)
                return null;
            if (op == KrashPracticeOp.Start)
            {
                if (scene != TestCommandScene.Editor) return WrongSceneReason;
                if (running) return AlreadyRunningReason;
                return editorParts > 0 ? null : NoShipReason;
            }
            if (scene != TestCommandScene.Flight) return WrongSceneReason;
            return running ? null : NotRunningReason;
        }

        /// <summary>
        /// Pure: what a poll does. <paramref name="framesSinceStart"/> counts from the command,
        /// <paramref name="resultsFrames"/> how long the results window has been up (0 = it is
        /// not), <paramref name="settledFrames"/> how long <see cref="IsSettled"/> has held.
        /// </summary>
        internal static KrashPracticePollAction DecidePoll(KrashPracticeOp op, TestCommandScene scene,
            bool launchPressed, int framesSinceStart, int resultsFrames, int settledFrames, bool expired)
        {
            if (scene == TestCommandScene.MainMenu)
                return KrashPracticePollAction.ReturnedToMenu;
            if (expired)
                return KrashPracticePollAction.Timeout;
            if (op == KrashPracticeOp.Start && !launchPressed)
                return framesSinceStart >= WindowFrames
                    ? KrashPracticePollAction.PressLaunch : KrashPracticePollAction.NotYet;
            if (op == KrashPracticeOp.End && resultsFrames >= ResultsFrames)
                return KrashPracticePollAction.CloseResults;
            return settledFrames >= SettleFrames ? KrashPracticePollAction.Ok : KrashPracticePollAction.NotYet;
        }

        /// <summary>
        /// Pure: whether the scene is the one the op ends in. <paramref name="sceneReady"/> is the
        /// scene's own readiness (the editor up; in FLIGHT the vessel unpacked, and for a restart
        /// not the one the restart began with).
        /// </summary>
        internal static bool IsSettled(KrashPracticeOp op, TestCommandScene scene, bool running, bool sceneReady)
        {
            if (!sceneReady)
                return false;
            switch (op)
            {
                case KrashPracticeOp.Start:
                case KrashPracticeOp.Restart:
                    return running && scene == TestCommandScene.Flight;
                case KrashPracticeOp.End:
                    return !running && scene == TestCommandScene.Editor;
                default:
                    return !running;
            }
        }

        internal static string FormatStartLine(KrashPracticeOp op, string scene, string ship, double ut, string funds)
        {
            return "krashpractice begin: op=" + Token(op) + " scene=" + (scene ?? string.Empty)
                + " ship=" + (ship ?? string.Empty)
                + " ut=" + ut.ToString("F1", CultureInfo.InvariantCulture) + " funds=" + (funds ?? "n/a");
        }

        internal static string FormatCompleteLine(KrashPracticeOp op, string scene, bool running, bool parsekOff,
            double ut, string funds, double elapsed)
        {
            CultureInfo ic = CultureInfo.InvariantCulture;
            return "krashpractice complete: op=" + Token(op) + " scene=" + (scene ?? string.Empty)
                + " running=" + (running ? "true" : "false")
                + " parsekOff=" + (parsekOff ? "true" : "false")
                + " ut=" + ut.ToString("F1", ic)
                + " funds=" + (funds ?? "n/a")
                + " elapsed=" + elapsed.ToString("F1", ic) + "s";
        }

        internal static string FormatFunds(double? funds)
        {
            return funds.HasValue ? funds.Value.ToString("R", CultureInfo.InvariantCulture) : "n/a";
        }

        internal static List<KeyValuePair<string, string>> BuildOkPayload(KrashPracticeOp op, string scene,
            bool running, bool parsekOff, double ut, string funds)
        {
            return new List<KeyValuePair<string, string>>
            {
                new KeyValuePair<string, string>("op", Token(op)),
                new KeyValuePair<string, string>("scene", scene ?? string.Empty),
                new KeyValuePair<string, string>("running", running ? "true" : "false"),
                new KeyValuePair<string, string>("parsekOff", parsekOff ? "true" : "false"),
                new KeyValuePair<string, string>("ut", ut.ToString("F1", CultureInfo.InvariantCulture)),
                new KeyValuePair<string, string>("funds", funds ?? "n/a"),
            };
        }
    }
}
