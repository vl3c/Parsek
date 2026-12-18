using System.Collections.Generic;

namespace Parsek
{
    /// <summary>
    /// When Parsek first ran on this save, read off the seed rows' own
    /// <see cref="GameAction.ParsekStartUT"/> stamps. The seed rows keep ledger UT 0 so every
    /// walk applies them first; this moment is only for display (the Timeline's start rows)
    /// and for dating the contracts adopted at install (<see cref="PreLedgerContractAdoption"/>).
    /// </summary>
    internal static class ParsekStartMoment
    {
        /// <summary>
        /// A start inside this many seconds of UT 0 is a new career (Parsek present from the
        /// start): one Kerbin day, the shorter of the two stock calendars' days, so the
        /// answer does not depend on the calendar setting.
        /// </summary>
        internal const double NewCareerWindowSeconds = 21600.0;

        /// <summary>
        /// Pure: the earliest finite <see cref="GameAction.ParsekStartUT"/> on a seed row of
        /// <paramref name="actions"/>, or NaN when no seed carries one. The earliest, because
        /// the three seeds can be read a little apart (each waits for its own scenario
        /// module), and a seed whose reading was deferred long after the others must not
        /// move the start.
        /// </summary>
        internal static double ResolveStartUT(IReadOnlyList<GameAction> actions)
        {
            double start = double.NaN;
            if (actions == null)
                return start;
            for (int i = 0; i < actions.Count; i++)
            {
                GameAction a = actions[i];
                if (a == null || !IsSeedRow(a.Type))
                    continue;
                double ut = a.ParsekStartUT;
                if (double.IsNaN(ut) || double.IsInfinity(ut))
                    continue;
                if (double.IsNaN(start) || ut < start)
                    start = ut;
            }
            return start;
        }

        // The three seed row types (RecalculationEngine.IsSeedType), spelled out here so this
        // display helper reads no recalculation type.
        private static bool IsSeedRow(GameActionType type)
        {
            return type == GameActionType.FundsInitial
                || type == GameActionType.ScienceInitial
                || type == GameActionType.ReputationInitial;
        }

        /// <summary>
        /// Pure: true when <paramref name="startUT"/> says Parsek was installed into a career
        /// already under way (a recorded start past the first day). False for NaN (no stamp:
        /// a seed from before the stamp existed, or a career-start fallback) and for a start
        /// inside <see cref="NewCareerWindowSeconds"/>.
        /// </summary>
        internal static bool IsMidCareerStart(double startUT)
        {
            return !double.IsNaN(startUT) && !double.IsInfinity(startUT)
                && startUT >= NewCareerWindowSeconds;
        }
    }
}
