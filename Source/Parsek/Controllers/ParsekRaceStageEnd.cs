using System;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace Parsek
{
    /// <summary>
    /// Opens the dialog at the end of a stage (design 7.10): at the Space Center, once for each end, when the rivals were
    /// looked at for the first time after it. Who is flying then finds it on coming home.
    /// </summary>
    internal static class ParsekRaceStageEnd
    {
        /// <summary>A dialog of Parsek's own about the flight the player comes from is up by then.</summary>
        private const float SettleSeconds = 2f;
        private const double WaitLogSeconds = 300;

        internal static Func<bool> CanAskForTesting;
        internal static Func<RaceSession, RaceSetupDialog> DialogForTesting;

        internal static void Tick(RaceSession session)
        {
            if (!session.Sync.IsAskDue)
                return;
            string waitsFor = WaitsFor(SettleSeconds);
            if (waitsFor != null)
            {
                ParsekLog.InfoRateLimited("Race", "stage-end-waits-" + waitsFor, "The end of a stage: the question waits: reason=" + waitsFor, WaitLogSeconds);
                return;
            }
            session.Sync.NoteAsked();
            ParsekLog.Info("Race", "The end of a stage: the player is asked what next");
            (DialogForTesting != null ? DialogForTesting(session) : RaceSetupDialog.InGame(session)).AskWhatNext();
        }

        /// <summary>Whether the dialog will open now or in a moment, in the place of the message about the result.</summary>
        internal static bool TakesResult()
        {
            return WaitsFor(0f) == null;
        }

        /// <summary>Why the question cannot come now; null when it can.</summary>
        /// <param name="settled">How long the scene must have been up, in seconds.</param>
        private static string WaitsFor(float settled)
        {
            if (CanAskForTesting != null)
                return CanAskForTesting() ? null : "test";
            return !RaceFreeze.WritesAllowed(out _) ? "frozen"
                : ParsekScenario.IsFlightUndecided ? "flight-undecided" : SpaceCenterWaitsFor(settled);
        }

        // A screen of a building holds the lock on the buildings (decompiled KSP 1.12.5), as the pause menu does. The
        // welcome window of a new career is a dialog too.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static string SpaceCenterWaitsFor(float settled)
        {
            return HighLogic.LoadedScene != GameScenes.SPACECENTER ? "scene"
                : Time.timeSinceLevelLoad < settled ? "scene-starts"
                : PopupDialog.CheckForOpenDialogs() ? "dialog-open"
                : KSCPauseMenu.Instance != null ? "pause-menu"
                : InputLockManager.IsLocked(ControlTypes.KSC_FACILITIES) ? "buildings-locked" : null;
        }
    }
}
