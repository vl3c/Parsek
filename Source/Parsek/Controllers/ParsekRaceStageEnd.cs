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

        internal static Func<bool> CanAskForTesting;
        internal static Func<RaceSession, RaceSetupDialog> DialogForTesting;

        internal static void Tick(RaceSession session)
        {
            if (!session.Sync.IsAskDue || !CanAsk(SettleSeconds))
                return;
            session.Sync.NoteAsked();
            ParsekLog.Info("Race", "The end of a stage: the player is asked what next");
            (DialogForTesting != null ? DialogForTesting(session) : RaceSetupDialog.InGame(session)).AskWhatNext();
        }

        /// <summary>Whether the dialog will open now or in a moment, in the place of the message about the result.</summary>
        internal static bool TakesResult()
        {
            return CanAsk(0f);
        }

        /// <summary>Nothing else is open at the Space Center.</summary>
        /// <param name="settled">How long the scene must have been up, in seconds.</param>
        private static bool CanAsk(float settled)
        {
            return CanAskForTesting != null ? CanAskForTesting()
                : RaceFreeze.WritesAllowed(out _) && !ParsekScenario.IsFlightUndecided && IsSpaceCenterFree(settled);
        }

        // A screen of a building holds the lock on the buildings (decompiled KSP 1.12.5), as the pause menu does.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool IsSpaceCenterFree(float settled)
        {
            return HighLogic.LoadedScene == GameScenes.SPACECENTER && Time.timeSinceLevelLoad >= settled
                && !PopupDialog.CheckForOpenDialogs() && KSCPauseMenu.Instance == null
                && !InputLockManager.IsLocked(ControlTypes.KSC_FACILITIES);
        }
    }
}
