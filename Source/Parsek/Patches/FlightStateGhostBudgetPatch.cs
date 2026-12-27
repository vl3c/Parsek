using System;
using System.Collections.Generic;
using System.Globalization;
using HarmonyLib;

namespace Parsek.Patches
{
    /// <summary>
    /// Keeps ghost map ProtoVessels out of stock's save-time vessel budget, and holds that budget
    /// to <see cref="RaceDebrisLimit"/> in a race save.
    ///
    /// <para>
    /// Stock <c>FlightState()</c> (the parameterless constructor <c>Game.Updated</c> calls
    /// when the scene has a planetarium) walks every non-dead vessel in
    /// <c>FlightGlobals.Vessels</c>, then, unless <c>GameSettings.MAX_VESSELS_BUDGET</c> is
    /// -1, drops non-persistent Debris-typed vessels (oldest first) until the list fits the
    /// budget. Ghost map vessels are live, persistent, non-Debris vessels in FLIGHT and
    /// TRACKSTATION, so they are never dropped themselves but each one COUNTS, and
    /// <c>GhostMapPresence.StripFromSave</c> removes them only later, from
    /// <c>ParsekScenario.OnSave</c>. Without this patch every ghost pushes one real debris
    /// vessel out of the save.
    /// </para>
    ///
    /// <para>
    /// The prefix raises the global budget by the number of ghost map vessels the
    /// constructor will walk; the finalizer restores the captured value whether the
    /// constructor returned or threw, so the raised value can never outlive the one
    /// synchronous build (and so can never be written to settings.cfg). A budget of -1
    /// (no limit) is left alone.
    /// </para>
    ///
    /// <para>
    /// The race limit is applied here and not by a patch of its own: it lowers the same global for
    /// the same build, and the ghosts are added on top of the lowered number. It follows
    /// <see cref="RaceGate.HasRaceMark"/>, so it holds while Parsek is inert. Two vessels are never
    /// dropped by it: the debris piece the player is flying, and the one of <see cref="BuildKeeping"/>.
    /// </para>
    /// </summary>
    [HarmonyPatch(typeof(FlightState), MethodType.Constructor, new Type[0])]
    internal static class FlightStateGhostBudgetPatch
    {
        internal const int UnlimitedBudget = -1;

        internal struct BudgetAdjustment
        {
            public bool Applied;
            public int OriginalBudget;
            public int AdjustedBudget;
            public int GhostCount;
            /// <summary>The budget real vessels get: the player's, or the race limit when that is lower.</summary>
            public int HeldBudget;
            /// <summary>The debris vessel this build must hold; null when there is none.</summary>
            public Vessel Kept;
        }

        // The debris vessel about to be flown, for the length of BuildKeeping; otherwise null.
        private static Vessel keptDebris;

        /// <summary>Runs a save whose build keeps <paramref name="vessel"/> although it is debris.</summary>
        internal static void BuildKeeping(Vessel vessel, Action save)
        {
            keptDebris = vessel;
            try
            {
                save();
            }
            finally
            {
                keptDebris = null;
            }
        }

        /// <summary>Test seam: replaces the live ghost-vessel count.</summary>
        internal static Func<int> GhostCountOverrideForTesting;

        internal static void ResetForTesting()
        {
            GhostCountOverrideForTesting = null;
        }

        /// <summary>
        /// True when the budget must be raised for this build: a budget is in force (not -1)
        /// and at least one ghost map vessel would be counted against it.
        /// </summary>
        internal static bool ShouldAdjust(int budget, int ghostCount)
        {
            return budget != UnlimitedBudget && ghostCount > 0;
        }

        /// <summary>
        /// The budget stock should see so that real vessels get the player's whole budget:
        /// the player's budget plus one slot per counted ghost, saturating at
        /// <see cref="int.MaxValue"/>. Returns the input unchanged when no adjustment applies.
        /// </summary>
        internal static int ComputeAdjustedBudget(int budget, int ghostCount)
        {
            if (!ShouldAdjust(budget, ghostCount))
                return budget;
            long sum = (long)budget + ghostCount;
            return sum > int.MaxValue ? int.MaxValue : (int)sum;
        }

        /// <summary>
        /// Counts the vessels stock's constructor will put on its list that are ghost map
        /// vessels. Each entry is (pid, isDead); dead vessels are skipped by stock before the
        /// budget walk, so they are not counted here either.
        /// </summary>
        internal static int CountGhostVessels(
            IEnumerable<KeyValuePair<uint, bool>> pidAndDead,
            Func<uint, bool> isGhostMapVessel)
        {
            if (pidAndDead == null || isGhostMapVessel == null)
                return 0;
            int count = 0;
            foreach (var entry in pidAndDead)
            {
                if (entry.Value)
                    continue;
                if (isGhostMapVessel(entry.Key))
                    count++;
            }
            return count;
        }

        internal static string FormatAdjustmentLog(BudgetAdjustment adjustment)
        {
            return string.Format(CultureInfo.InvariantCulture,
                "FlightState vessel budget: excluded {0} ghost map vessel(s) from the stock " +
                "save budget, MAX_VESSELS_BUDGET {1} -> {2} for this build (restored after)",
                adjustment.GhostCount,
                adjustment.HeldBudget,
                adjustment.AdjustedBudget);
        }

        internal static string FormatRaceLimitLog(BudgetAdjustment adjustment)
        {
            return string.Format(CultureInfo.InvariantCulture,
                "FlightState vessel budget: race debris limit, MAX_VESSELS_BUDGET {0} -> {1} " +
                "for this build (restored after)",
                adjustment.OriginalBudget,
                adjustment.HeldBudget);
        }

        /// <summary>
        /// Captures the current budget, holds it to the race limit in a race save, raises it when
        /// ghosts would count, and returns what was done. Split from the Harmony prefix so an
        /// in-game test can drive the same prefix/finalizer pair around a real
        /// <c>new FlightState()</c>.
        /// </summary>
        internal static BudgetAdjustment Apply(int ghostCount, bool raceSave)
        {
            int original = GameSettings.MAX_VESSELS_BUDGET;
            int held = raceSave ? RaceDebrisLimit.Hold(original) : original;
            var adjustment = new BudgetAdjustment
            {
                OriginalBudget = original,
                HeldBudget = held,
                AdjustedBudget = ComputeAdjustedBudget(held, ghostCount),
                GhostCount = ghostCount
            };
            bool ghostsExcluded = ShouldAdjust(held, ghostCount);
            adjustment.Applied = held != original || ghostsExcluded;
            if (!adjustment.Applied)
                return adjustment;

            // Log BEFORE the write: nothing after the write may throw, or the prefix would
            // lose the captured state and the finalizer could not restore the budget.
            if (held != original)
                ParsekLog.Info("Race", FormatRaceLimitLog(adjustment));
            if (ghostsExcluded)
                ParsekLog.Info("GhostMap", FormatAdjustmentLog(adjustment));
            GameSettings.MAX_VESSELS_BUDGET = adjustment.AdjustedBudget;
            return adjustment;
        }

        internal static void Restore(BudgetAdjustment adjustment)
        {
            if (!adjustment.Applied)
                return;
            GameSettings.MAX_VESSELS_BUDGET = adjustment.OriginalBudget;
        }

        /// <summary>
        /// Stock never drops a vessel whose type is above Debris (<c>Vessel.isCommandable</c>), and the
        /// type is a plain field the snapshot copies, so a debris vessel is kept by another type for
        /// the length of the build. Returns the vessel to give its type back, or null.
        /// </summary>
        internal static Vessel Keep(Vessel vessel)
        {
            if (ReferenceEquals(vessel, null) || vessel.vesselType != VesselType.Debris)
                return null;
            vessel.vesselType = VesselType.Unknown;
            return vessel;
        }

        internal static void GiveTypeBack(Vessel kept)
        {
            if (ReferenceEquals(kept, null))
                return;
            kept.vesselType = VesselType.Debris;
            if (kept.protoVessel != null)
                kept.protoVessel.vesselType = VesselType.Debris;
        }

        private static int CountLiveGhostMapVessels()
        {
            if (GhostCountOverrideForTesting != null)
                return GhostCountOverrideForTesting();
            if (GhostMapPresence.RegisteredGhostMapVesselCount == 0 && !CameraDroneIdentity.Exists)
                return 0;

            List<Vessel> vessels = FlightGlobals.Vessels;
            if (vessels == null)
                return 0;
            var entries = new List<KeyValuePair<uint, bool>>(vessels.Count);
            for (int i = 0; i < vessels.Count; i++)
            {
                Vessel v = vessels[i];
                if (v == null)
                    continue;
                entries.Add(new KeyValuePair<uint, bool>(
                    v.persistentId, v.state == Vessel.State.DEAD));
            }
            // The far-watch camera drone counts like a ghost (design-far-watch.md 6.4).
            return CountGhostVessels(entries, GhostMapPresence.IsGhostOrDroneVessel);
        }

        static void Prefix(out BudgetAdjustment __state)
        {
            __state = default(BudgetAdjustment);
            int ghostCount = 0;
            try
            {
                ghostCount = CountLiveGhostMapVessels();
            }
            catch (Exception ex)
            {
                // Never block a save: without a ghost count the ghosts are counted as stock
                // counts them, and the race limit still holds.
                ParsekLog.Warn("GhostMap",
                    "FlightState vessel budget: ghost exclusion failed, ghosts count against the budget: " +
                    ex.GetType().Name + ": " + ex.Message);
            }
            bool raceSave = RaceGate.HasRaceMark;
            __state = Apply(ghostCount, raceSave);
            if (raceSave)
                __state.Kept = Keep(keptDebris ?? FarWatchPlayerVessel.Resolve());
        }

        static void Finalizer(BudgetAdjustment __state)
        {
            Restore(__state);
            GiveTypeBack(__state.Kept);
        }
    }
}
