using System.Collections.Generic;

namespace Parsek
{
    /// <summary>
    /// Encapsulates all rewind state that survives scene changes via static fields.
    /// Mutation is controlled through BeginRewind/EndRewind/SetAdjustedUT/SetQuicksaveVesselPids.
    /// Previously these 8 fields were scattered across RecordingStore.
    /// </summary>
    internal static class RewindContext
    {
        // The load-transition state: every property below. The Cold reset and the test reset
        // replace the whole object (ResetForTesting), so a field added here is cleared with the rest.
        private sealed class ColdResetState
        {
            internal bool IsRewinding;
            internal bool RewindResourceAdjustmentInProgress;
            internal double RewindUT;
            internal double RewindAdjustedUT;
            internal BudgetSummary RewindReserved;
            internal double RewindBaselineFunds;
            internal double RewindBaselineScience;
            internal float RewindBaselineRep;
            internal HashSet<uint> RewindQuicksaveVesselPids;
            internal HashSet<string> RewindHistoricalSpawnKeepRecordingIds;
            internal RewindSpawnScope.RewindSaveInventory RewindSaveInventory;
            internal HashSet<string> RewindMaterializeRecordingIds;
            internal HashSet<string> RewindFlagsOwedRecordingIds;
            internal RewindSpawnScope.RewindSaveInventory PendingRestoredWorldInventory;
            internal string PendingRestoredWorldContext;
            internal string PendingRestoredWorldExemptTreeId;
            internal IReadOnlyList<Logistics.Route> RewindSaveRoutes;
            internal double RewindSaveClockUT = double.NaN;
            internal double RewindSaveOwnClockUT = double.NaN;
            internal double RewindSaveLedgerHeldThroughUT = double.NaN;
            internal ConfigNode RewindSaveLedger;
            internal IReadOnlyList<Logistics.RouteEvent> RewindSaveEvents;
            internal bool RewindGameWrittenToPersistent;
        }

        private static ColdResetState state = new ColdResetState();

        internal static bool IsRewinding { get => state.IsRewinding; private set => state.IsRewinding = value; }

        /// <summary>
        /// True while the deferred plain-Rewind-to-Launch resource adjustment coroutine
        /// (<c>ParsekScenario.ApplyRewindResourceAdjustment</c>) is in flight, i.e. between
        /// scheduling the coroutine in <c>HandleRewindOnLoad</c> and the authoritative
        /// <c>RecalculateAndPatch(adjustedUT)</c> completing. This is the FIFTH
        /// time-travel signal for the recalc drawdown guard (Blocker 1): it is the ONLY
        /// authoritative-reduction signal true at the deferred recalc, because by then
        /// <see cref="EndRewind"/> has cleared <see cref="IsRewinding"/> and a plain rewind
        /// has no re-fly marker / merge journal / tombstone path. Owned by the coroutine's
        /// lifetime: set synchronously before scheduling, cleared by the coroutine's
        /// try/finally (authoritative) and by the next scene's <c>ParsekScenario.OnAwake</c>
        /// (race-free fail-safe for host-destroyed-mid-wait). NOT cleared by
        /// <see cref="EndRewind"/>, which runs before the coroutine resumes.
        /// </summary>
        internal static bool RewindResourceAdjustmentInProgress { get => state.RewindResourceAdjustmentInProgress; private set => state.RewindResourceAdjustmentInProgress = value; }
        internal static double RewindUT { get => state.RewindUT; private set => state.RewindUT = value; }
        internal static double RewindAdjustedUT { get => state.RewindAdjustedUT; private set => state.RewindAdjustedUT = value; }
        internal static BudgetSummary RewindReserved { get => state.RewindReserved; private set => state.RewindReserved = value; }

        /// <summary>
        /// Baseline resource values from the rewind-target recording's PreLaunch snapshot.
        /// Used by the deferred coroutine to compute absolute-target resource corrections
        /// (idempotent regardless of what Funding.OnLoad restores from the save).
        /// </summary>
        internal static double RewindBaselineFunds { get => state.RewindBaselineFunds; private set => state.RewindBaselineFunds = value; }
        internal static double RewindBaselineScience { get => state.RewindBaselineScience; private set => state.RewindBaselineScience = value; }
        internal static float RewindBaselineRep { get => state.RewindBaselineRep; private set => state.RewindBaselineRep = value; }

        /// <summary>
        /// PIDs of vessels that existed in the rewind quicksave.
        /// Used by StripFuturePrelaunchVessels to whitelist known-good PRELAUNCH vessels
        /// (e.g. the player's pad vessel) and strip only unknown ones from the future.
        /// </summary>
        internal static HashSet<uint> RewindQuicksaveVesselPids { get => state.RewindQuicksaveVesselPids; private set => state.RewindQuicksaveVesselPids = value; }

        /// <summary>
        /// Ids of committed recordings whose spawned vessel the plain rewind's pre-load strip
        /// KEPT as committed history (no recording that replays after the rewind re-produces
        /// it). The OnLoad playback reset preserves these recordings' spawn state so the kept
        /// vessel stays linked to its recording. Null when the rewind kept nothing or did not
        /// pre-process a save.
        /// </summary>
        internal static HashSet<string> RewindHistoricalSpawnKeepRecordingIds { get => state.RewindHistoricalSpawnKeepRecordingIds; private set => state.RewindHistoricalSpawnKeepRecordingIds = value; }

        /// <summary>
        /// What the rewind save itself holds, read from the file before the strip resolver runs
        /// (<see cref="RewindSpawnScope.RewindSaveInventory"/>): its vessels by (pid, launch guid)
        /// and the recording ids its Parsek scenario knew. Null when no save was pre-processed.
        /// </summary>
        internal static RewindSpawnScope.RewindSaveInventory RewindSaveInventory { get => state.RewindSaveInventory; private set => state.RewindSaveInventory = value; }

        /// <summary>
        /// Ids of committed recordings the plain rewind must bring back although they are
        /// historical (<see cref="RewindSpawnScope.ResolveRewindMaterializePlan"/>): committed
        /// history the rewind save does not hold. The OnLoad playback reset latches them into
        /// replay scope, so their remaining ghost plays and their end vessel and flags come back.
        /// Null when there is nothing to bring back.
        /// </summary>
        internal static HashSet<string> RewindMaterializeRecordingIds { get => state.RewindMaterializeRecordingIds; private set => state.RewindMaterializeRecordingIds = value; }

        /// <summary>The recordings the rewind plants only the flags of
        /// (<see cref="RewindSpawnScope.RewindMaterializePlan.FlagsOwedIds"/>); null when none.</summary>
        internal static HashSet<string> RewindFlagsOwedRecordingIds { get => state.RewindFlagsOwedRecordingIds; private set => state.RewindFlagsOwedRecordingIds = value; }

        /// <summary>
        /// The committed routes the rewind save's own <c>ParsekScenario</c> node carries, read
        /// from the parsed save before the scene load (the rewind's OnLoad node is persistent.sfs,
        /// not the rewind save). <c>HandleRewindOnLoad</c> gives each kept route its loop position
        /// back from it. Null when no rewind save was parsed or it held no Parsek scenario.
        /// </summary>
        internal static IReadOnlyList<Logistics.Route> RewindSaveRoutes { get => state.RewindSaveRoutes; private set => state.RewindSaveRoutes = value; }

        /// <summary>
        /// The rewind save's own UT, the moment <see cref="RewindSaveRoutes"/> describes: the UT the
        /// save was written at, before the lead-time windback that gives
        /// <see cref="RewindAdjustedUT"/> (equal to it when the load winds nothing back). The
        /// go-back route reconcile keys its cutoff to it. NaN when unset.
        /// </summary>
        internal static double RewindSaveClockUT { get => state.RewindSaveClockUT; private set => state.RewindSaveClockUT = value; }

        /// <summary>
        /// The rewind save's own clock before any route state floor it carries raises it
        /// (<see cref="RewindSaveClockUT"/> is that clock raised to the floor). Below
        /// <see cref="RewindSaveClockUT"/> only for a rewind save written inside an earlier
        /// go-back's lead-time window. NaN when unset.
        /// </summary>
        internal static double RewindSaveOwnClockUT { get => state.RewindSaveOwnClockUT; private set => state.RewindSaveOwnClockUT = value; }

        /// <summary>
        /// The ledger held-through UT the rewind save itself carries
        /// (<see cref="LedgerHeldWindow.ValueName"/>, a save written inside an earlier
        /// Rewind-to-Launch lead window), read from the parsed save before the scene load. NaN
        /// when it carries none or no save was parsed. <c>HandleRewindOnLoad</c> sets the new
        /// floor from it (<see cref="LedgerHeldWindow.ResolveAtRewind"/>).
        /// </summary>
        internal static double RewindSaveLedgerHeldThroughUT { get => state.RewindSaveLedgerHeldThroughUT; private set => state.RewindSaveLedgerHeldThroughUT = value; }

        /// <summary>
        /// The rewind save's own <c>GAME_STATE/LEDGER</c> node, read from the parsed save before
        /// the scene load, because the rewind's OnLoad node carries the session's ledger
        /// (<c>RevertInterceptor.SpliceLiveParsekScenarioNode</c>): its timeline breaks name the
        /// timeline the save was written on (<see cref="StockShadowTakeBack.NoteLoad"/>). Null
        /// when the save has none or no save was parsed.
        /// </summary>
        internal static ConfigNode RewindSaveLedger { get => state.RewindSaveLedger; private set => state.RewindSaveLedger = value; }

        /// <summary>
        /// The route events the rewind save's own <c>ROUTE_EVENT_LOG</c> holds, read with
        /// <see cref="RewindSaveRoutes"/>. Null when not read.
        /// </summary>
        internal static IReadOnlyList<Logistics.RouteEvent> RewindSaveEvents { get => state.RewindSaveEvents; private set => state.RewindSaveEvents = value; }

        /// <summary>
        /// True once the rewind wrote its own game (the pre-processed rewind save, carrying the
        /// live Parsek node) to persistent.sfs for the Space Center start to reload. A scene-exit
        /// save of the scene being left must not overwrite it before that reload
        /// (<c>SceneExitInterceptor.SafeWritePersistent</c> skips while it is set).
        /// </summary>
        internal static bool RewindGameWrittenToPersistent { get => state.RewindGameWrittenToPersistent; private set => state.RewindGameWrittenToPersistent = value; }

        /// <summary>Marks the rewind game as written to persistent.sfs (see <see cref="RewindGameWrittenToPersistent"/>).</summary>
        internal static void MarkRewindGameWrittenToPersistent()
        {
            RewindGameWrittenToPersistent = true;
            ParsekLog.Verbose("RewindContext", "MarkRewindGameWrittenToPersistent: rewind game is persistent.sfs until the rewind ends");
        }

        /// <summary>
        /// Sets all rewind state at the start of a rewind operation.
        /// RewindAdjustedUT and RewindQuicksaveVesselPids are set separately
        /// (after LoadGame and PreProcessRewindSave respectively).
        /// </summary>
        internal static void BeginRewind(double ut, BudgetSummary reserved,
            double baselineFunds, double baselineScience, float baselineRep)
        {
            IsRewinding = true;
            RewindUT = ut;
            RewindGameWrittenToPersistent = false;
            RewindHistoricalSpawnKeepRecordingIds = null;
            RewindSaveInventory = null;
            RewindMaterializeRecordingIds = null;
            RewindFlagsOwedRecordingIds = null;
            RewindSaveRoutes = null;
            RewindSaveClockUT = double.NaN;
            RewindSaveOwnClockUT = double.NaN;
            RewindSaveLedgerHeldThroughUT = double.NaN;
            RewindSaveLedger = null;
            RewindSaveEvents = null;
            RewindReserved = reserved;
            RewindBaselineFunds = baselineFunds;
            RewindBaselineScience = baselineScience;
            RewindBaselineRep = baselineRep;

            ParsekLog.Info("RewindContext",
                $"BeginRewind: UT={ut:F1}, baselineFunds={baselineFunds:F1}, " +
                $"baselineSci={baselineScience:F1}, baselineRep={baselineRep:F1}, " +
                $"reservedFunds={reserved.reservedFunds:F1}, " +
                $"reservedSci={reserved.reservedScience:F1}, " +
                $"reservedRep={reserved.reservedReputation:F1}");
        }

        /// <summary>
        /// Clears all rewind state at the end of a rewind operation.
        /// </summary>
        internal static void EndRewind()
        {
            IsRewinding = false;
            RewindUT = 0;
            RewindAdjustedUT = 0;
            RewindReserved = default(BudgetSummary);
            RewindBaselineFunds = 0;
            RewindBaselineScience = 0;
            RewindBaselineRep = 0;
            RewindQuicksaveVesselPids = null;
            RewindHistoricalSpawnKeepRecordingIds = null;
            RewindSaveInventory = null;
            RewindMaterializeRecordingIds = null;
            RewindFlagsOwedRecordingIds = null;
            RewindSaveRoutes = null;
            RewindSaveClockUT = double.NaN;
            RewindSaveOwnClockUT = double.NaN;
            RewindSaveLedgerHeldThroughUT = double.NaN;
            RewindSaveLedger = null;
            RewindSaveEvents = null;
            RewindGameWrittenToPersistent = false;

            ParsekLog.Info("RewindContext", "EndRewind: all rewind flags cleared");
        }

        /// <summary>
        /// Marks the deferred plain-rewind resource adjustment as in progress (signal 5
        /// for the recalc drawdown guard). Called synchronously in
        /// <c>HandleRewindOnLoad</c> immediately before the coroutine is scheduled, so the
        /// flag is true before <see cref="EndRewind"/> clears <see cref="IsRewinding"/>.
        /// </summary>
        internal static void BeginRewindResourceAdjustment()
        {
            RewindResourceAdjustmentInProgress = true;
            ParsekLog.Info("RewindContext",
                "BeginRewindResourceAdjustment: deferred rewind resource adjustment in progress (drawdown-guard signal 5 ON)");
        }

        /// <summary>
        /// Clears the deferred plain-rewind resource adjustment flag (signal 5). Called from
        /// the coroutine's try/finally after the authoritative recalc and as a no-op
        /// fail-safe from the next scene's OnAwake. Idempotent.
        /// </summary>
        internal static void EndRewindResourceAdjustment()
        {
            if (!RewindResourceAdjustmentInProgress)
                return;
            RewindResourceAdjustmentInProgress = false;
            ParsekLog.Info("RewindContext",
                "EndRewindResourceAdjustment: deferred rewind resource adjustment complete (drawdown-guard signal 5 OFF)");
        }

        /// <summary>
        /// Sets the adjusted UT captured from the preprocessed save file after LoadGame.
        /// Called separately from BeginRewind because the adjusted UT is only known
        /// after PreProcessRewindSave + LoadGame.
        /// </summary>
        internal static void SetAdjustedUT(double ut)
        {
            RewindAdjustedUT = ut;
            ParsekLog.Verbose("RewindContext", $"SetAdjustedUT: {ut:F1}");
        }

        /// <summary>
        /// Sets the PIDs of vessels surviving in the rewind quicksave.
        /// Called from PreProcessRewindSave after stripping future vessels.
        /// </summary>
        internal static void SetQuicksaveVesselPids(HashSet<uint> pids)
        {
            RewindQuicksaveVesselPids = pids;
            int count = pids?.Count ?? 0;
            ParsekLog.Verbose("RewindContext",
                $"SetQuicksaveVesselPids: {count} PID(s)");
        }

        /// <summary>
        /// Sets the ids of recordings whose spawned vessel the pre-load strip kept as
        /// committed history. Called from the rewind strip-scope resolver.
        /// </summary>
        internal static void SetHistoricalSpawnKeepRecordingIds(HashSet<string> ids)
        {
            RewindHistoricalSpawnKeepRecordingIds = ids != null && ids.Count > 0 ? ids : null;
            int count = RewindHistoricalSpawnKeepRecordingIds?.Count ?? 0;
            ParsekLog.Verbose("RewindContext",
                $"SetHistoricalSpawnKeepRecordingIds: {count} recording(s)");
        }

        /// <summary>
        /// Sets what the rewind save holds (see <see cref="RewindSaveInventory"/>). Called from
        /// the rewind save pre-process before the strip resolver reads it.
        /// </summary>
        internal static void SetRewindSaveInventory(RewindSpawnScope.RewindSaveInventory inventory)
        {
            RewindSaveInventory = inventory;
            ParsekLog.Verbose("RewindContext",
                "SetRewindSaveInventory: " + (inventory == null ? "none" : inventory.Describe()));
        }

        /// <summary>
        /// Sets the ids of the historical recordings the rewind brings back (see
        /// <see cref="RewindMaterializeRecordingIds"/>). Called from the rewind strip-scope resolver.
        /// </summary>
        internal static void SetRewindMaterializeRecordingIds(HashSet<string> ids, HashSet<string> flagsOwed = null)
        {
            RewindFlagsOwedRecordingIds = flagsOwed != null && flagsOwed.Count > 0 ? flagsOwed : null;
            RewindMaterializeRecordingIds = ids != null && ids.Count > 0 ? ids : null;
            int count = RewindMaterializeRecordingIds?.Count ?? 0;
            ParsekLog.Verbose("RewindContext",
                $"SetRewindMaterializeRecordingIds: {count} recording(s), flagsOwed={RewindFlagsOwedRecordingIds?.Count ?? 0}");
        }

        /// <summary>
        /// Parks what a rewind point's quicksave knew (its recordings and chains; the vessels are
        /// added when the world is read) for the restored-world reconcile of the load it starts
        /// (<paramref name="context"/>: <see cref="RewindSpawnScope.RestoredWorldContextReFlyStart"/>
        /// or <see cref="RewindSpawnScope.RestoredWorldContextDiscardReFly"/>), with the tree the
        /// reconcile leaves alone (the Re-Fly session's own). Replaces any parked one.
        /// </summary>
        internal static void SetPendingRestoredWorldInventory(
            RewindSpawnScope.RewindSaveInventory inventory, string context, string exemptTreeId)
        {
            state.PendingRestoredWorldInventory = inventory;
            state.PendingRestoredWorldContext = inventory != null ? context : null;
            state.PendingRestoredWorldExemptTreeId = inventory != null ? exemptTreeId : null;
            ParsekLog.Verbose("RewindContext",
                "SetPendingRestoredWorldInventory: context=" + (context ?? "<none>") +
                " exemptTree=" + (exemptTreeId ?? "<none>") + " " +
                (inventory == null ? "none" : inventory.Describe()));
        }

        /// <summary>
        /// The restored-world inventory parked for <paramref name="context"/>, left in its slot;
        /// null when none is parked or it was parked for another context.
        /// </summary>
        internal static RewindSpawnScope.RewindSaveInventory PeekPendingRestoredWorldInventory(string context)
        {
            return string.Equals(state.PendingRestoredWorldContext, context, System.StringComparison.Ordinal)
                ? state.PendingRestoredWorldInventory : null;
        }

        /// <summary>
        /// Takes the parked restored-world inventory for <paramref name="context"/> and clears
        /// the slot. One parked for another context is dropped (logged) and null returned.
        /// </summary>
        internal static RewindSpawnScope.RewindSaveInventory TakePendingRestoredWorldInventory(
            string context, out string exemptTreeId)
        {
            RewindSpawnScope.RewindSaveInventory inventory = state.PendingRestoredWorldInventory;
            string parkedContext = state.PendingRestoredWorldContext;
            exemptTreeId = state.PendingRestoredWorldExemptTreeId;
            state.PendingRestoredWorldInventory = null;
            state.PendingRestoredWorldContext = null;
            state.PendingRestoredWorldExemptTreeId = null;
            if (inventory != null && !string.Equals(parkedContext, context, System.StringComparison.Ordinal))
            {
                ParsekLog.Info("RewindContext",
                    "TakePendingRestoredWorldInventory: dropped an inventory parked for " +
                    (parkedContext ?? "<none>") + " (asked for " + (context ?? "<none>") + ")");
                exemptTreeId = null;
                return null;
            }
            return inventory;
        }

        /// <summary>
        /// Sets the rewind save's own committed routes and UT, read from the parsed save
        /// before the scene load (see <see cref="RewindSaveRoutes"/>).
        /// </summary>
        internal static void SetRewindSaveRoutes(IReadOnlyList<Logistics.Route> routes, double clockUT)
        {
            SetRewindSaveRoutes(routes, clockUT, clockUT, null);
        }

        /// <summary>
        /// <see cref="SetRewindSaveRoutes(IReadOnlyList{Logistics.Route}, double)"/> plus the
        /// save's own clock before the floor raise (<paramref name="ownClockUT"/>) and its route
        /// events (<paramref name="savedEvents"/>), which decide whether the save's cycle
        /// counters go back with the loop position (<c>RouteLoadReconcile.ReconcileAtGoBackRewind</c>).
        /// </summary>
        internal static void SetRewindSaveRoutes(
            IReadOnlyList<Logistics.Route> routes, double clockUT, double ownClockUT,
            IReadOnlyList<Logistics.RouteEvent> savedEvents)
        {
            RewindSaveRoutes = routes;
            RewindSaveClockUT = clockUT;
            RewindSaveOwnClockUT = ownClockUT;
            RewindSaveEvents = savedEvents;
            ParsekLog.Verbose("RewindContext",
                $"SetRewindSaveRoutes: {(routes == null ? "none" : routes.Count.ToString(System.Globalization.CultureInfo.InvariantCulture))} route(s) " +
                $"clockUT={clockUT.ToString("R", System.Globalization.CultureInfo.InvariantCulture)} " +
                $"ownClockUT={ownClockUT.ToString("R", System.Globalization.CultureInfo.InvariantCulture)} " +
                $"savedEvents={(savedEvents == null ? "none" : savedEvents.Count.ToString(System.Globalization.CultureInfo.InvariantCulture))}");
        }

        /// <summary>
        /// Sets the ledger held-through UT the parsed rewind save carries (see
        /// <see cref="RewindSaveLedgerHeldThroughUT"/>).
        /// </summary>
        internal static void SetRewindSaveLedgerHeldThroughUT(double heldThroughUT)
        {
            RewindSaveLedgerHeldThroughUT = heldThroughUT;
            ParsekLog.Verbose("RewindContext",
                "SetRewindSaveLedgerHeldThroughUT: " +
                (double.IsNaN(heldThroughUT) ? "none" : heldThroughUT.ToString("R", System.Globalization.CultureInfo.InvariantCulture)));
        }

        /// <summary>Keeps the parsed rewind save's own ledger node (see
        /// <see cref="RewindSaveLedger"/>).</summary>
        internal static void SetRewindSaveLedger(ConfigNode ledger)
        {
            RewindSaveLedger = ledger;
            ParsekLog.Verbose("RewindContext",
                "SetRewindSaveLedger: " + (ledger == null ? "none" : "present"));
        }

        /// <summary>
        /// Cold-load reset (GC1-SAVE-SCOPED-STATE-LEFTOVERS): a Cold load is never a rewind's own
        /// load (<c>LoadReconcilePolicy.ClassifyEarly</c> classifies a rewinding load PlainRewind
        /// unless <c>initialLoadDone</c> is false, which no rewind initiator produces), so rewind
        /// state still set here is left over from a rewind whose reload never settled. Clears every
        /// field; Warns when it was live.
        /// </summary>
        internal static void ResetForSaveLoad(string reason)
        {
            bool stale = IsRewinding || RewindResourceAdjustmentInProgress;
            if (stale)
                ParsekLog.Warn("RewindContext",
                    $"Cold load cleared stale rewind state: isRewinding={IsRewinding} " +
                    $"adjustmentInProgress={RewindResourceAdjustmentInProgress} rewindUT={RewindUT:F1} " +
                    $"reason={reason ?? "unspecified"}");
            ResetForTesting();
        }

        /// <summary>
        /// Resets all state without logging. Unit tests, and the body of <see cref="ResetForSaveLoad"/>.
        /// </summary>
        internal static void ResetForTesting()
        {
            state = new ColdResetState();
        }
    }
}
