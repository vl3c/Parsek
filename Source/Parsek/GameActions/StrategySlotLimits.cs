using System;
using System.Runtime.CompilerServices;

namespace Parsek
{
    /// <summary>
    /// How many strategies the Administration building lets run at once, per ledger level.
    /// Stock's own table is 1 / 3 / 5; <c>GameVariables.GetActiveStrategyLimit</c> is virtual and
    /// CustomBarnKit overrides it, so the live answer is asked first. Strategia keeps one of
    /// those slots free for a level change (<see cref="StrategiaStrategies.ReservedSlots"/>).
    /// </summary>
    internal static class StrategySlotLimits
    {
        /// <summary>Test seam for the live table. Null in production.</summary>
        internal static Func<int, int> LiveLimitProviderForTesting;

        /// <summary>The limit at a 1-based ledger level.</summary>
        internal static int ForLevel(int level)
        {
            return Usable(LiveLimit(level), StrategiaStrategies.ReservedSlots());
        }

        /// <summary>Pure: the slots a new strategy may take of <paramref name="limit"/>.</summary>
        internal static int Usable(int limit, int reserved)
        {
            return Math.Max(0, limit - reserved);
        }

        /// <summary>Pure: stock's table (KSP 1.12.5): level 1 = 1, 2 = 3, 3 = 5.</summary>
        internal static int StockLimit(int level)
        {
            switch (level)
            {
                case 1: return 1;   // Level 1 (unupgraded)
                case 2: return 3;   // Level 2
                default: return 5;  // Level 3+
            }
        }

        private static int LiveLimit(int level)
        {
            var seam = LiveLimitProviderForTesting;
            if (seam != null) return seam(level);
            try
            {
                return ReadLiveLimit(level);
            }
            catch (Exception ex)
            {
                ParsekLog.VerboseRateLimited("StrategyReservation", "slot-table-unavailable",
                    "stock's strategy slot table unreadable, using 1 / 3 / 5 (" + ex.GetType().Name + ")");
                return StockLimit(level);
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static int ReadLiveLimit(int level)
        {
            GameVariables variables = GameVariables.Instance;
            if (ReferenceEquals(variables, null)) return StockLimit(level);
            return variables.GetActiveStrategyLimit(StockFacilityLevels.NormalizedFromLedgerLevel(
                KspFacilityIds.ToUpgradeableFacilityId("Administration"), level));
        }
    }
}
