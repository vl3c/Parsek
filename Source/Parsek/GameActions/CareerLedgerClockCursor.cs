using System;

namespace Parsek
{
    /// <summary>
    /// Keeps the career ledger in step with a clock that moves with no scene change (the
    /// Space Center and Tracking Station warp, and the flight clock at 1x or in warp). Each
    /// scene loads with the current-UT cutoff,
    /// so committed actions still ahead of the clock are filtered out of the patched career;
    /// when the clock reaches the next such action (or moves backward) this runs one
    /// live-timeline recalculation at the new UT. Per frame it costs a cached lookup and two
    /// comparisons; the recalculation runs once per crossed action. A scene may let the clock
    /// pass rows without one (<c>passesWithoutRecalculation</c>): the cursor moves on, and the
    /// next recalculation's window still starts at the last one.
    /// </summary>
    internal sealed class CareerLedgerClockCursor
    {
        internal const double AdvanceEpsilonSeconds = 0.05;

        private readonly string reasonPrefix;
        private readonly Func<double, double> nextActionUTAfter;
        private readonly Action<double, string> recalculate;
        private readonly Action<double, double, string> afterRecalculate;
        private readonly Func<double, double, bool> passesWithoutRecalculation;

        private double lastCutoffUT = double.NaN;
        // The clock of the last rows passed without a recalculation, or of a recalculation
        // made elsewhere (NoteRecalculated), since lastCutoffUT; NaN when none.
        private double passedUT = double.NaN;
        private int cachedNextActionVersion = int.MinValue;
        private double cachedNextActionAfterUT = double.NaN;
        private double cachedNextActionUT = double.PositiveInfinity;

        /// <param name="reasonPrefix">Scene tag for the recalculation reason, e.g. "ksc"
        /// gives "ksc-clock" / "ksc-clock-backward".</param>
        /// <param name="nextActionUTAfter">Test seam; defaults to the live ledger, cached on
        /// <see cref="Ledger.StateVersion"/>.</param>
        /// <param name="recalculate">Test seam; defaults to
        /// <see cref="LedgerOrchestrator.RecalculateAndPatchForClockAdvance"/>, which lets
        /// the reached committed-future rows past the drawdown guard.</param>
        /// <param name="afterRecalculate">Optional, called after each recalculation with the
        /// crossing window (exclusive start: the previous cutoff at the ledger's now; inclusive
        /// end: the new clock) and the reason. The flight scene applies the building rows of
        /// that window here while a flight tree defers the ordinary patch.</param>
        /// <param name="passesWithoutRecalculation">Optional, asked when the clock reaches a
        /// row: given the stretch since the last reached row (exclusive, inclusive), true when
        /// nothing in it changes the career
        /// (<see cref="LedgerOrchestrator.ClockPassesCrewRowsOnly"/>, the flight scene;
        /// <see cref="LedgerOrchestrator.ClockPassesRecalculatedRowsOnly"/>, the Space Center and
        /// the Tracking Station). Null: every row recalculates.</param>
        internal CareerLedgerClockCursor(
            string reasonPrefix,
            Func<double, double> nextActionUTAfter = null,
            Action<double, string> recalculate = null,
            Action<double, double, string> afterRecalculate = null,
            Func<double, double, bool> passesWithoutRecalculation = null)
        {
            this.reasonPrefix = string.IsNullOrEmpty(reasonPrefix) ? "scene" : reasonPrefix;
            this.nextActionUTAfter = nextActionUTAfter;
            this.recalculate = recalculate ?? LedgerOrchestrator.RecalculateAndPatchForClockAdvance;
            this.afterRecalculate = afterRecalculate;
            this.passesWithoutRecalculation = passesWithoutRecalculation;
        }

        internal double LastCutoffUT => lastCutoffUT;

        /// <summary>
        /// Another caller recalculated at <paramref name="clockUT"/> (the flight scene's crew
        /// hold release). A clock that later moves back behind it must recalculate.
        /// </summary>
        internal void NoteRecalculated(double clockUT)
        {
            if (double.IsNaN(passedUT) || clockUT > passedUT)
                passedUT = clockUT;
        }

        /// <summary>
        /// Advances the cursor to <paramref name="currentUT"/>. The first valid frame only
        /// seeds it (the scene load already recalculated at that clock). Returns true when
        /// it recalculated.
        /// </summary>
        internal bool Advance(double currentUT)
        {
            if (double.IsNaN(currentUT) || double.IsInfinity(currentUT))
                return false;

            if (ParsekKSC.ShouldSeedCareerLedgerForKscUT(currentUT, lastCutoffUT))
            {
                lastCutoffUT = currentUT;
                return false;
            }

            // Rows up to the ledger held-through UT are in the loaded world (a Rewind-to-Launch
            // lead window): reaching one is no crossing, so the next row that is one lies after it.
            double windowAfterUT = LedgerHeldWindow.ResolveLedgerNowUT(lastCutoffUT);
            double reachedUT = passedUT > lastCutoffUT ? passedUT : lastCutoffUT;
            double ledgerReachedUT = LedgerHeldWindow.ResolveLedgerNowUT(reachedUT);
            double nextActionUT = GetNextActionUTAfter(ledgerReachedUT);
            if (!ParsekKSC.ShouldAdvanceCareerLedgerForKscUT(
                    currentUT, reachedUT, nextActionUT, AdvanceEpsilonSeconds))
                return false;

            // Forward only. The rows passed before were judged then and left the same career.
            if (passesWithoutRecalculation != null && currentUT >= nextActionUT
                && passesWithoutRecalculation(ledgerReachedUT, currentUT))
            {
                passedUT = currentUT;
                return false;
            }

            string reason = FormatReason(reasonPrefix, currentUT, reachedUT, AdvanceEpsilonSeconds);
            recalculate(currentUT, reason);
            if (afterRecalculate != null)
                afterRecalculate(windowAfterUT, currentUT, reason);

            // Advance even if a pending/live tree makes the internal patch defer; tree
            // resolution runs its own recalc, while retrying here every frame would spam
            // full ledger walks.
            lastCutoffUT = currentUT;
            passedUT = double.NaN;
            return true;
        }

        internal static string FormatReason(
            string reasonPrefix, double currentUT, double lastAppliedUT, double epsilon)
        {
            return currentUT < lastAppliedUT - epsilon
                ? reasonPrefix + "-clock-backward"
                : reasonPrefix + "-clock";
        }

        private double GetNextActionUTAfter(double afterUT)
        {
            if (nextActionUTAfter != null)
                return nextActionUTAfter(afterUT);

            int ledgerVersion = Ledger.StateVersion;
            if (!ParsekKSC.IsKscLedgerNextActionCacheValid(
                    cachedNextActionVersion,
                    cachedNextActionAfterUT,
                    ledgerVersion,
                    afterUT))
            {
                cachedNextActionVersion = ledgerVersion;
                cachedNextActionAfterUT = afterUT;
                if (!LedgerOrchestrator.TryGetNextActionUTAfter(afterUT, out cachedNextActionUT))
                    cachedNextActionUT = double.PositiveInfinity;
            }

            return cachedNextActionUT;
        }
    }
}
