using System;
using System.Runtime.CompilerServices;

namespace Parsek
{
    /// <summary>
    /// The player's stock debris setting, as the end-of-recording spawn of a debris
    /// recording reads it (todo REPLAY-ORBITING-DEBRIS-NOT-RESTORED, owner ruling 2026-12-01:
    /// debris left in orbit comes back as a real vessel after a rewind and fast-forward).
    ///
    /// <para>Stock's "Max Persistent Debris" (main menu Settings, General) is
    /// <c>GameSettings.MAX_VESSELS_BUDGET</c>: -1 keeps every vessel, 0 drops every debris
    /// vessel from every save, any other value drops the oldest debris vessels at each save
    /// until the save holds at most that many vessels (<c>FlightState</c>'s constructor;
    /// trace in <c>docs/dev/research/ksp-settings-debris-budget-trace-2026-09-26.md</c>).
    /// A debris vessel Parsek spawns keeps its snapshot type (<c>Debris</c>), so stock's own
    /// save-time rule already applies to it like to any other debris. The one value Parsek
    /// itself reads is 0: the player's game never keeps debris, so a debris recording does
    /// not spawn at all instead of spawning a vessel stock drops at the next save.</para>
    /// </summary>
    internal static class StockDebrisSettings
    {
        /// <summary>Stock's "keep every vessel" value of <c>MAX_VESSELS_BUDGET</c>.</summary>
        internal const int UnlimitedBudget = -1;

        /// <summary>Test seam: when set, read instead of <c>GameSettings.MAX_VESSELS_BUDGET</c>.</summary>
        internal static int? MaxPersistentDebrisForTesting;

        /// <summary>
        /// The player's Max Persistent Debris value. Outside a running game (a unit test with
        /// no override) the stock field has never been loaded and reads 0, because stock sets
        /// it only in <c>GameSettings.SetDefaultValues</c> and its settings.cfg parse, not in a
        /// static initializer (decompiled); so outside play, or when the setting cannot be
        /// read, it answers <see cref="UnlimitedBudget"/>, the answer that keeps debris, and
        /// the spawn decision falls back to its other gates.
        /// </summary>
        internal static int MaxPersistentDebris()
        {
            if (MaxPersistentDebrisForTesting.HasValue)
                return MaxPersistentDebrisForTesting.Value;
            try
            {
                if (!ReadApplicationIsPlayingCore())
                    return UnlimitedBudget;
                return ReadMaxVesselsBudgetCore();
            }
            catch (TypeInitializationException) { return UnlimitedBudget; }
            catch (MissingMethodException) { return UnlimitedBudget; }
            catch (System.Security.SecurityException) { return UnlimitedBudget; }
            catch (MissingFieldException) { return UnlimitedBudget; }
        }

        // Application.isPlaying is an internal call: kept in its own non-inlined method so
        // the catch above is in place when a headless host fails to resolve it.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool ReadApplicationIsPlayingCore()
        {
            return UnityEngine.Application.isPlaying;
        }

        /// <summary>
        /// True when the player's game keeps no debris vessel across a save
        /// (Max Persistent Debris = 0). Pure over <paramref name="maxPersistentDebris"/>.
        /// </summary>
        internal static bool KeepsNoDebris(int maxPersistentDebris)
        {
            return maxPersistentDebris == 0;
        }

        // Kept out of the caller's body so a headless caller's catch is established before
        // the GameSettings type loads.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static int ReadMaxVesselsBudgetCore()
        {
            return GameSettings.MAX_VESSELS_BUDGET;
        }
    }
}
