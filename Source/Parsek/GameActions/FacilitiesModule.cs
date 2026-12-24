using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    /// <summary>
    /// Facilities resource module. Tracks KSC facility upgrade levels and destruction/repair state.
    ///
    /// Implements the recalculation walk from design doc section 10:
    ///   - FacilityUpgrade: sets facility to the target level
    ///   - FacilityDestruction: marks facility as destroyed (level preserved for repair)
    ///   - FacilityRepair: clears destroyed flag, restoring facility to its pre-destruction level
    ///
    /// Facility upgrade and repair costs flow into the FundsModule as FundsSpending actions.
    /// This module does NOT handle cost accounting — it only tracks derived visual/level state.
    ///
    /// Registered at the Facilities tier in the RecalculationEngine, dispatched after
    /// first-tier, strategy transform, and second-tier modules.
    ///
    /// Pure computation — no KSP state access.
    ///
    /// A facility the walk has no row for yet starts at its install level
    /// (<see cref="SetInstallLevels"/>, the earliest game-state baseline's reading), or at
    /// level 1 when that baseline does not name it. On a new career the two agree; on a
    /// career Parsek was installed into, a building upgraded before the install keeps its
    /// level when its post-install rows leave the walk.
    /// </summary>
    internal class FacilitiesModule : IResourceModule
    {
        private const string Tag = "Facilities";
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;

        /// <summary>
        /// Per-facility tracking state: level and destroyed flag.
        /// Level starts at the facility's install level (else 1) for unknown facilities.
        /// </summary>
        internal struct FacilityState
        {
            /// <summary>Current upgrade level (1 = basic, 2 = upgraded, 3 = fully upgraded).</summary>
            public int Level;

            /// <summary>The 0-based level and how many the building had, from the last level
            /// change of a building with its own number of levels
            /// (<see cref="GameAction.FacilityLevelCount"/>); a count of 0 means
            /// <see cref="Level"/> is the level.</summary>
            public int LevelIndex;
            public int LevelCount;

            /// <summary>Whether the facility is currently destroyed.</summary>
            public bool Destroyed;
        }

        /// <summary>Per-facility state keyed by facilityId (e.g. "LaunchPad", "VehicleAssemblyBuilding").</summary>
        private readonly Dictionary<string, FacilityState> facilities = new Dictionary<string, FacilityState>();

        /// <summary>The facility levels the walk owns so far (design 3.15 step 6): the same book
        /// <see cref="FundsModule"/> charges by, so a level the walk already has is neither
        /// charged nor applied again.</summary>
        private readonly PurchaseOwnershipBook ownership = new PurchaseOwnershipBook();

        /// <summary>Per facility id, the ledger tier it had when Parsek's first baseline was
        /// captured (the install). Not cleared by <see cref="Reset"/>: the orchestrator sets
        /// it before every walk.</summary>
        private readonly Dictionary<string, int> installLevels =
            new Dictionary<string, int>(System.StringComparer.Ordinal);

        /// <summary>
        /// Sets the install levels the walk starts an unwalked facility at (see the class
        /// summary). Null or empty means every facility starts at level 1.
        /// </summary>
        internal void SetInstallLevels(IReadOnlyDictionary<string, int> levels)
        {
            installLevels.Clear();
            if (levels == null)
                return;
            foreach (var kvp in levels)
            {
                if (!string.IsNullOrEmpty(kvp.Key))
                    installLevels[kvp.Key] = ClampLedgerLevel(kvp.Value);
            }
        }

        /// <summary>The install levels (see <see cref="SetInstallLevels"/>).</summary>
        internal IReadOnlyDictionary<string, int> GetInstallLevels()
        {
            return installLevels;
        }

        /// <summary>The level an unwalked facility starts at: its install level, else 1.</summary>
        internal int GetInstallLevelOrDefault(string facilityId)
        {
            int level;
            if (facilityId != null && installLevels.TryGetValue(facilityId, out level))
                return level;
            return 1;
        }

        internal bool TryGetInstallLevel(string facilityId, out int level)
        {
            level = 1;
            return facilityId != null && installLevels.TryGetValue(facilityId, out level);
        }

        /// <summary>
        /// Pure: the ledger tier (1 = basic, 2 = upgraded, 3 = fully upgraded) of a stock
        /// normalized facility level (0, 0.5, 1 for stock's three tiers), the same mapping
        /// the upgrade row converter uses, clamped to 1..3.
        /// </summary>
        internal static int LedgerLevelFromNormalized(string facilityId, float normalizedLevel)
        {
            return StockFacilityLevels.LedgerLevelFromNormalized(facilityId, normalizedLevel);
        }

        private static int ClampLedgerLevel(int level)
        {
            if (level < 1) return 1;
            if (level > 3) return 3;
            return level;
        }

        /// <summary>
        /// Pure: the install levels read off the EARLIEST baseline (lowest UT; the first
        /// capture of a save is the install, and the rewind prune always keeps it). Only that
        /// baseline is read: a later one holds levels the ledger's own upgrade rows made, so
        /// a facility the earliest baseline does not name (captured where no facility was
        /// loaded) stays out and starts at level 1, as before. A facility named by ANY
        /// <see cref="GameActionType.FacilityUpgrade"/> row of <paramref name="ledgerActions"/>
        /// (any state: tombstoned, superseded, unflown; null reads as none) at or before that
        /// baseline's UT starts at level 1: the baseline was read after a ledger-paid upgrade,
        /// so its level is not one the player bought outside the ledger, and taking it as the
        /// default would keep the upgrade when its row leaves the walk.
        /// <paramref name="ledgerPaidFallbacks"/> counts those facilities.
        /// </summary>
        internal static Dictionary<string, int> ResolveInstallLevels(
            IReadOnlyList<GameStateBaseline> baselines,
            IReadOnlyList<GameAction> ledgerActions,
            out int ledgerPaidFallbacks)
        {
            ledgerPaidFallbacks = 0;
            var result = new Dictionary<string, int>(System.StringComparer.Ordinal);
            if (baselines == null)
                return result;

            GameStateBaseline earliest = null;
            for (int i = 0; i < baselines.Count; i++)
            {
                var candidate = baselines[i];
                if (candidate == null)
                    continue;
                if (earliest == null || candidate.ut < earliest.ut)
                    earliest = candidate;
            }
            if (earliest == null || earliest.facilityLevels == null)
                return result;

            HashSet<string> paidBeforeBaseline = null;
            if (ledgerActions != null)
            {
                for (int i = 0; i < ledgerActions.Count; i++)
                {
                    GameAction a = ledgerActions[i];
                    if (a == null || a.Type != GameActionType.FacilityUpgrade
                        || string.IsNullOrEmpty(a.FacilityId) || a.UT > earliest.ut)
                        continue;
                    if (paidBeforeBaseline == null)
                        paidBeforeBaseline = new HashSet<string>(System.StringComparer.Ordinal);
                    paidBeforeBaseline.Add(KspFacilityIds.ToUpgradeableFacilityId(a.FacilityId));
                }
            }

            foreach (var kvp in earliest.facilityLevels)
            {
                if (string.IsNullOrEmpty(kvp.Key))
                    continue;
                if (paidBeforeBaseline != null
                    && paidBeforeBaseline.Contains(KspFacilityIds.ToUpgradeableFacilityId(kvp.Key)))
                {
                    result[kvp.Key] = 1;
                    ledgerPaidFallbacks++;
                    continue;
                }
                result[kvp.Key] = LedgerLevelFromNormalized(kvp.Key, kvp.Value);
            }
            return result;
        }

        // ================================================================
        // IResourceModule
        // ================================================================

        /// <summary>
        /// Resets all facility state before a recalculation walk.
        /// Clears all tracked facilities — they will be re-derived from actions.
        /// </summary>
        public void Reset()
        {
            int previousCount = facilities.Count;
            facilities.Clear();
            ownership.Reset();
            ParsekLog.Verbose(Tag, $"Reset: cleared {previousCount.ToString(IC)} tracked facilities");
        }

        /// <summary>
        /// Pre-pass: no-op for facilities module.
        /// Facility state is derived purely from the action walk — no aggregate information needed.
        /// </summary>
        public bool PrePass(List<GameAction> actions, double? walkNowUT = null)
        {
            // No pre-pass needed for facilities; walkNowUT is ignored.
            return false;
        }

        /// <summary>
        /// Processes a single game action during the recalculation walk.
        /// Handles FacilityUpgrade, FacilityDestruction, and FacilityRepair;
        /// ignores all other action types.
        /// </summary>
        public void ProcessAction(GameAction action)
        {
            if (action == null)
                return;

            switch (action.Type)
            {
                case GameActionType.FacilityUpgrade:
                    ProcessUpgrade(action);
                    break;
                case GameActionType.FacilityDestruction:
                    ProcessDestruction(action);
                    break;
                case GameActionType.FacilityRepair:
                    ProcessRepair(action);
                    break;
                // All other action types: ignore silently
            }
        }

        // ================================================================
        // Action processing
        // ================================================================

        /// <summary>
        /// Processes FacilityUpgrade: sets the facility level to action.ToLevel.
        /// If the facility was destroyed, the upgrade still sets the new level
        /// (destruction state is preserved — the player must repair separately).
        /// A row for a level the walk already has (the purchase state rule, design 3.15
        /// step 6: an old timeline's upgrade a rewind bought again earlier) changes nothing,
        /// so the level never dips below one the walk paid for.
        /// </summary>
        private void ProcessUpgrade(GameAction action)
        {
            string facilityId = action.FacilityId ?? "";
            int toLevel = action.ToLevel;

            string holder;
            if (ownership.IsAlreadyOwned(action, out holder))
            {
                FacilityState current;
                int level = facilities.TryGetValue(facilityId, out current)
                    ? current.Level
                    : GetInstallLevelOrDefault(facilityId);
                ParsekLog.Info(Tag,
                    $"Upgrade not applied: facility={facilityId} toLevel={toLevel.ToString(IC)} " +
                    $"rebuild={action.FacilityDowngrade.ToString(IC)} is already owned (held by {holder}, " +
                    $"captured after this row); level stays {level.ToString(IC)}, " +
                    $"UT={action.UT.ToString("R", IC)}");
                return;
            }
            ownership.RecordCharged(action);

            FacilityState state;
            if (!facilities.TryGetValue(facilityId, out state))
            {
                state = new FacilityState { Level = GetInstallLevelOrDefault(facilityId), Destroyed = false };
            }

            int previousLevel = state.Level;
            state.Level = toLevel;
            state.LevelIndex = action.FacilityLevelIndex;
            state.LevelCount = action.FacilityLevelCount;
            facilities[facilityId] = state;

            ParsekLog.Info(Tag,
                $"Upgrade: facility={facilityId}, " +
                $"fromLevel={previousLevel.ToString(IC)}, " +
                $"toLevel={toLevel.ToString(IC)}, " +
                (state.LevelCount > 0
                    ? $"ownLevel={action.FacilityLevelNumber.ToString(IC)} of {state.LevelCount.ToString(IC)}, "
                    : "") +
                $"destroyed={state.Destroyed.ToString(IC)}, " +
                $"UT={action.UT.ToString("R", IC)}");
        }

        /// <summary>
        /// Processes FacilityDestruction: marks the facility as destroyed.
        /// The level is preserved so that repair restores the correct level.
        /// </summary>
        private void ProcessDestruction(GameAction action)
        {
            string facilityId = action.FacilityId ?? "";

            FacilityState state;
            if (!facilities.TryGetValue(facilityId, out state))
            {
                state = new FacilityState { Level = GetInstallLevelOrDefault(facilityId), Destroyed = false };
            }

            state.Destroyed = true;
            facilities[facilityId] = state;

            ParsekLog.Info(Tag,
                $"Destruction: facility={facilityId}, " +
                $"level={state.Level.ToString(IC)}, " +
                $"recordingId={action.RecordingId ?? "(none)"}, " +
                $"UT={action.UT.ToString("R", IC)}");
        }

        /// <summary>
        /// Processes FacilityRepair: clears the destroyed flag, restoring the facility
        /// to its pre-destruction level. The level is not changed by repair.
        /// </summary>
        private void ProcessRepair(GameAction action)
        {
            string facilityId = action.FacilityId ?? "";

            FacilityState state;
            if (!facilities.TryGetValue(facilityId, out state))
            {
                state = new FacilityState { Level = GetInstallLevelOrDefault(facilityId), Destroyed = false };
            }

            bool wasDestroyed = state.Destroyed;
            state.Destroyed = false;
            facilities[facilityId] = state;

            ParsekLog.Info(Tag,
                $"Repair: facility={facilityId}, " +
                $"level={state.Level.ToString(IC)}, " +
                $"wasDestroyed={wasDestroyed.ToString(IC)}, " +
                $"UT={action.UT.ToString("R", IC)}");
        }

        // ================================================================
        // Query methods
        // ================================================================

        /// <summary>
        /// Returns the current level of a facility.
        /// Returns its install level (else 1) if the facility has not been seen in any action.
        /// </summary>
        internal int GetFacilityLevel(string facilityId)
        {
            if (facilityId == null)
                return 1;

            FacilityState state;
            if (facilities.TryGetValue(facilityId, out state))
                return state.Level;

            return GetInstallLevelOrDefault(facilityId);
        }

        /// <summary>
        /// Returns whether a facility is currently destroyed.
        /// Returns false if the facility has not been seen in any action.
        /// </summary>
        internal bool IsFacilityDestroyed(string facilityId)
        {
            if (facilityId == null)
                return false;

            FacilityState state;
            if (facilities.TryGetValue(facilityId, out state))
                return state.Destroyed;

            return false;
        }

        /// <summary>
        /// Returns the full state of a facility (level + destroyed flag).
        /// Returns the default state (install level else 1, destroyed=false) if the facility
        /// has not been seen.
        /// </summary>
        internal FacilityState GetFacilityState(string facilityId)
        {
            if (facilityId == null)
                return new FacilityState { Level = 1, Destroyed = false };

            FacilityState state;
            if (facilities.TryGetValue(facilityId, out state))
                return state;

            return new FacilityState { Level = GetInstallLevelOrDefault(facilityId), Destroyed = false };
        }

        internal bool TryGetFacilityState(string facilityId, out FacilityState state)
        {
            if (facilityId == null)
            {
                state = default(FacilityState);
                return false;
            }

            return facilities.TryGetValue(facilityId, out state);
        }

        /// <summary>
        /// Returns a read-only view of all tracked facilities for patching KSP state on warp exit.
        /// The dictionary maps facilityId to current FacilityState.
        /// </summary>
        internal IReadOnlyDictionary<string, FacilityState> GetAllFacilities()
        {
            return facilities;
        }

        /// <summary>Returns the number of tracked facilities (for diagnostics).</summary>
        internal int FacilityCount => facilities.Count;

        public void PostWalk() { }
    }
}
