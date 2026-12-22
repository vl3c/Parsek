using System;
using System.Diagnostics;
using System.Globalization;

namespace Parsek
{
    /// <summary>
    /// The race freeze (multiplayer plan R1-25): the one question asked before any write of race
    /// data, to <c>Parsek/Race/</c> or to the shared folder, and before any import.
    ///
    /// <para><see cref="ReasonRewatch"/>: a Mission Rewatch runs, from its first step until the
    /// return's load. The visit plays an older copy of the save, and its end puts every file of
    /// the save folder back, <c>Parsek/Race/</c> included, so a race file written in the visit
    /// would be lost while its twin in the shared folder stayed.</para>
    ///
    /// <para><see cref="ReasonReturnPoint"/>: no visit runs, but an earlier one never put this save
    /// back (the game crashed in it and the recovery at the main menu failed). Its return point
    /// is still on disk and a later start puts the old files back, so a write now has the same
    /// fate. Asked in a race save only, and read from disk once per scene
    /// (<see cref="ForgetReturnPoint"/>), never per ask.</para>
    ///
    /// <para><see cref="ReasonInert"/>: the save carries a race mark and the race is not active
    /// (<see cref="RaceGate"/>), so Parsek is off in it. Never the plain "no active race": that is
    /// also the answer at the main menu, where a race is created, and in a single-player game.</para>
    ///
    /// <para>A caller that is refused keeps no queue: its next try works from the state it finds.
    /// Main thread only.</para>
    /// </summary>
    internal static class RaceFreeze
    {
        internal const string ReasonNone = "none";
        internal const string ReasonRewatch = "rewatch";
        internal const string ReasonReturnPoint = "return-point";
        internal const string ReasonInert = "inert";

        private const string Tag = "Race";

        // Whether a Mission Rewatch runs; null (no host yet) reads as none.
        private static Func<bool> rewatchRunning;

        // Whether the save being played has a return point a later start puts back: the reader (null
        // reads as none), and its answer since the last ForgetReturnPoint (null when not read yet).
        private static Func<bool> readReturnPoint;
        private static bool? returnPointOpen;

        // The freeze as last logged, and when it began.
        private static string loggedReason = ReasonNone;
        private static long frozenSince;

        /// <summary>
        /// The race host hands over the rewatch's answer at the game's start, because this module
        /// may not name Missions. Returns the answer it replaces.
        /// </summary>
        internal static Func<bool> Install(Func<bool> rewatchAnswer)
        {
            Func<bool> previous = rewatchRunning;
            rewatchRunning = rewatchAnswer;
            return previous;
        }

        /// <summary>The race host hands over the reader of the return point on disk.</summary>
        internal static void InstallReturnPoint(Func<bool> reader)
        {
            readReturnPoint = reader;
            returnPointOpen = null;
        }

        /// <summary>
        /// The next ask reads the return point again. The host calls it when a game is about to be
        /// entered and when it has loaded. Between those two a return point appears or goes only
        /// inside a visit, which <see cref="ReasonRewatch"/> covers, or at the main menu, where no
        /// race save is loaded.
        /// </summary>
        internal static void ForgetReturnPoint()
        {
            returnPointOpen = null;
        }

        private static bool ReturnPointOpen()
        {
            if (!returnPointOpen.HasValue)
                returnPointOpen = readReturnPoint != null && readReturnPoint();
            return returnPointOpen.Value;
        }

        /// <summary>
        /// True when race data may be written now; <paramref name="reason"/> is
        /// <see cref="ReasonNone"/> then and the freeze's reason otherwise. Logs each change once.
        /// A freeze is first logged in a race save only; one that outlives the save (a rewatch that
        /// could not put it back, held at the main menu) is logged as over only when it is.
        /// </summary>
        internal static bool WritesAllowed(out string reason)
        {
            bool rewatch = rewatchRunning != null && rewatchRunning();
            reason = Decide(rewatch, !rewatch && RaceGate.HasRaceMark && ReturnPointOpen(),
                RaceGate.HasRaceMark, RaceGate.IsRaceActive);
            if (RaceGate.HasRaceMark || reason == ReasonNone || loggedReason != ReasonNone)
                LogChange(reason);
            return reason == ReasonNone;
        }

        /// <summary>Pure: the freeze's reason, or <see cref="ReasonNone"/>.</summary>
        internal static string Decide(bool rewatch, bool returnPoint, bool hasRaceMark, bool isRaceActive)
        {
            if (rewatch)
                return ReasonRewatch;
            if (returnPoint)
                return ReasonReturnPoint;
            return hasRaceMark && !isRaceActive ? ReasonInert : ReasonNone;
        }

        private static void LogChange(string reason)
        {
            if (reason == loggedReason)
                return;
            long now = Stopwatch.GetTimestamp();
            if (reason == ReasonNone)
            {
                ParsekLog.Info(Tag, "Freeze: off after="
                    + ((now - frozenSince) / (double)Stopwatch.Frequency).ToString("0.0", CultureInfo.InvariantCulture)
                    + "s");
            }
            else
            {
                if (loggedReason == ReasonNone)
                    frozenSince = now;
                ParsekLog.Info(Tag, "Freeze: on reason=" + reason);
            }
            loggedReason = reason;
        }

        internal static void ResetForTesting()
        {
            rewatchRunning = null;
            readReturnPoint = null;
            returnPointOpen = null;
            loggedReason = ReasonNone;
            frozenSince = 0;
        }
    }
}
