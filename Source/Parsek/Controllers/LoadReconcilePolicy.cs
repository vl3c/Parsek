using System;
using System.Collections.Generic;

namespace Parsek
{
    /// <summary>
    /// What a <see cref="ParsekScenario.OnLoad"/> is, as far as reconciling Parsek state goes.
    /// <see cref="LoadReconcilePolicy.ClassifyEarly"/> names the first five kinds in the OnLoad
    /// prologue; <see cref="LoadReconcilePolicy.ClassifyRefined"/> splits an in-session load into
    /// the last three once the revert detector has run.
    /// </summary>
    internal enum LoadKind
    {
        /// <summary>A load that rebuilds Parsek from the save: game start, main menu, save-folder
        /// change, the test-batch crash-reconcile reload, the isolated batch baseline restore, and
        /// every load of a save file stock announced (<see cref="SaveFileLoadIntent"/>: F9, the
        /// pause-menu Load) that is not a revert (design-load-restores-the-save.md 4.1).</summary>
        Cold,
        /// <summary>Plain rewind (Rewind-to-Launch, Warp-to-game-start): <c>RewindContext.IsRewinding</c>.</summary>
        PlainRewind,
        /// <summary>Re-Fly invoke or Retry: <c>RewindInvokeContext.Pending</c>.</summary>
        ReFlyStart,
        /// <summary>The load Discard Re-fly issues (<see cref="DiscardReFlyLoadIntent"/>).</summary>
        DiscardReFly,
        /// <summary>A stock revert (<c>RevertDetector</c> consumed a revert kind, not a vessel switch).</summary>
        StockRevert,
        /// <summary>FLIGHT to FLIGHT with the clock moved backwards and no revert. No longer
        /// produced by stock F9, which is a save-file load and classifies <see cref="Cold"/>:
        /// only a load no stock path announced reaches it (a harness <c>LoadGame</c> without
        /// <c>playerLoad=true</c>, another mod's loader; the saveStamp canary warns on it).</summary>
        QuickloadFlight,
        /// <summary>Every other in-session load: scene change, same-instant reload, vessel-switch
        /// reload, Tracking Station Fly, and a load of a save file no stock path announced (the
        /// saveStamp canary warns on it). Stock F9 and the pause-menu Load classify
        /// <see cref="Cold"/>.</summary>
        InSessionOther,
    }

    /// <summary>
    /// The load kind as known in the OnLoad prologue, before the revert detector runs. The
    /// three refined in-session kinds share <see cref="InSession"/>; every state the prologue
    /// consumes must therefore have one decision for all three
    /// (<see cref="LoadReconcilePolicy.DecideEarly"/>).
    /// </summary>
    internal enum EarlyLoadKind
    {
        Cold,
        PlainRewind,
        ReFlyStart,
        DiscardReFly,
        InSession,
    }

    /// <summary>
    /// A piece of Parsek state a load must take a position on. The first nine are the staging
    /// nodes <c>ParsekScenario.LoadRewindStagingState</c> reads (see
    /// <see cref="LoadReconcilePolicy.StagingNodeCategories"/>).
    /// </summary>
    internal enum LoadStateCategory
    {
        SupersedeRows,
        RewindRetirements,
        LedgerTombstones,
        MergeJournal,
        RewindPoints,
        ReFlyMarker,
        TestBatchMarker,
        SwitchSegmentSession,
        StockActionIntent,
        /// <summary>Ledger rows with no recording id (KSC actions, launch-pad earnings) after the load's cutoff.</summary>
        UntaggedLedgerRowsAfterCutoff,
        /// <summary><c>GameStateRecorder.PendingScienceSubjects</c> (never serialized).</summary>
        PendingScience,
        Routes,
        CrewReplacements,
        KerbalSlots,
        GroupHierarchy,
        Missions,
        Milestones,
        /// <summary><c>VesselNameStore</c>: the player's vessel name decisions (design-vessel-and-mission-names.md 7.6).</summary>
        VesselNames,
        /// <summary><c>StockPoolReference</c>: the drawdown guard's per-pool last written value,
        /// counted rows (committed-value rule plan 2.4), saved in the PARSEK node; kept leaks are
        /// <c>StockPoolAdjustment</c> ledger rows.</summary>
        StockPoolReference,
        /// <summary><c>RewindVesselHold</c>: the vessels the last plain rewind held back for their
        /// committed future (rewind design 10.13), with the rewind save's copy of each, saved in
        /// the PARSEK node.</summary>
        RewindVesselHolds,
        /// <summary><c>LedgerHeldWindow</c>: the ledger held-through UT, the UT up to which the
        /// loaded world already holds the ledger rows after a Rewind-to-Launch lead window
        /// (todo REWIND-LEAD-WINDOW-KSC-ACTIONS-LAND-IN-THE-FUTURE), saved in the PARSEK node.</summary>
        LedgerHeldWindow,
        /// <summary><c>PlaybackScopeTracker</c>: the recordings in replay scope (BUG-B) and those
        /// the playhead was seen before, saved in the PARSEK node (todo
        /// REPLAY-SCOPE-LOST-ON-SAVE-LOAD).</summary>
        PlaybackReplayScope,
        /// <summary><c>RemovedReplayFlags</c>: the flags the player removed from the world, so no
        /// replay plants them again (todo LOOP-REPLAY-REPLANTS-REMOVED-FLAG), saved in the PARSEK
        /// node.</summary>
        RemovedReplayFlags,
        /// <summary><c>ShipyardBuilds</c>: the ships bases built and the base that paid for each
        /// (todo USI-KONSTRUCTION-AND-MKS), saved in the PARSEK node.</summary>
        ShipyardBuilds,
        /// <summary><c>AwayDriveLog</c>: the drives ships made while unloaded (BonVoyage) that no
        /// recording shows yet, saved in the PARSEK node.</summary>
        AwayDrives,
        /// <summary><c>RescueAcceptDeferrals</c>: the rescue contracts a contract rebuild re-activated
        /// in Flight or an editor, whose stranded vessel waits for the next Space Center or Tracking
        /// Station visit (todo CONTRACT-REBUILD-SKIPS-ACCEPT-WORLD-EFFECTS), saved in the PARSEK
        /// node.</summary>
        RescueAcceptDeferrals,
        /// <summary><c>AlarmShipLinks</c>: the ship of each stock alarm that was kept across a
        /// rewind (owner ruling 2026-12-29, flight recorder design 14.1), saved in the PARSEK
        /// node.</summary>
        AlarmShips,
        /// <summary><c>DamagedShips</c>: the recorded ships that died while a piece of them with
        /// crew or a command part stands, and which parts of the world those pieces are (flight
        /// recorder design 12.9.6), saved in the PARSEK node.</summary>
        DamagedShips,
        /// <summary><c>MissionLoopUnitBuilder.SaveRuns</c>: by what the looped and supply ships on their way
        /// are timed where a station has moved since, saved in the PARSEK node.</summary>
        LoopRuns,
        /// <summary><c>UnrecordedDepartures</c>: when vessels no recording covers left the world
        /// (recovered, terminated, destroyed), so a restored world that still holds one never
        /// pays it twice (todo REWIND-RESTORED-WORLD-PHASE-3 part B), saved in the PARSEK
        /// node.</summary>
        UnrecordedDepartures,
        /// <summary><c>RestoredWorldCarry</c>: the captured kerbals a committed hire still needs and
        /// the captured station clusters a committed recording carries, kept past a restored-world
        /// load's own scene (owner ruling 2026-12-11), saved in the PARSEK node.</summary>
        RestoredWorldCarry,
        /// <summary>Live-only ledger rows (<c>GameAction.IncomeReason</c> set: debug-menu cheats,
        /// mission and mod income) after the load's cutoff: <c>LiveOnlyIncome.ShouldDropOnLoad</c>
        /// keeps every one on Parsek's own time travel (owner rulings 2026-12-11; mission and mod
        /// income counted once, <c>LiveOnlyIncome.DecideAbsorb</c>) and, on a stock revert or a backwards
        /// load, drops only the ones made after the loaded state was saved.</summary>
        LiveOnlyLedgerRows,
        /// <summary><c>UninstallGapDetector</c>: the PARSEK node's <c>savedAtUT</c> stamp read
        /// against the loaded save's clock; a save played on while Parsek was uninstalled arms a
        /// <c>GAP_TAKEOVER</c> (docs/dev/design-uninstall-gap-takeover.md).</summary>
        UninstallGapDetection,
        /// <summary><c>RaceLink</c>: the race mark (design 6.1, 15.7), read by
        /// <c>ParsekRaceScenario.OnLoad</c> from the race scenario module's own node in the loaded
        /// save, never from the PARSEK node. Absent from every single-player save.</summary>
        RaceLink,
        /// <summary><c>RaceSharedMark</c>: how many of this player's standings were in the shared folder,
        /// in the race scenario module's own node. Absent from every single-player save.</summary>
        RaceSharedMark,
        /// <summary><c>RaceFactsNode</c>: whether Parsek's test tools ran in the player's save, and its dated
        /// marks (<c>SAVE_MARK</c>), and which ship made each first fly-by (<c>FLYBY</c>), in the race scenario module's
        /// own node. Absent from every single-player save.</summary>
        RaceFacts,
        /// <summary><c>Recording.TerminalSpawnSupersededByRecordingId</c>: the mark a docking puts on
        /// the committed ship it absorbs, so no replay spawns that ship again; saved on the
        /// recording's row (todo DOCK-MARK-SURVIVES-UNDONE-DOCK).</summary>
        DockSupersedeMarks,
        /// <summary><c>VesselEnded</c> ledger rows (race saves only: a vessel destroyed outside any
        /// recording). They name their owner recording, so the prune of the untagged rows never
        /// reaches them.</summary>
        VesselEndedRows,
    }

    /// <summary>What a load does with one category today.</summary>
    internal enum LoadReconcileAction
    {
        /// <summary>The load installs the copy the loaded save carries (for state kept in an
        /// external Parsek file, the copy a cold load reads).</summary>
        Save,
        /// <summary>The in-memory state survives; the load ignores the save's copy.</summary>
        Memory,
        /// <summary>The plain-rewind carry reinstalls the in-memory copy captured when the rewind started.</summary>
        RewindCarry,
        /// <summary>The Re-Fly reconciliation bundle, captured before the load, replaces the state after it.</summary>
        Bundle,
        /// <summary>Kept from memory and reconciled against the load's cutoff UT.</summary>
        ReconcileAtCutoff,
        /// <summary>Split by owner: <c>ParsekScenario.ApplyInSessionStagedStateHandoffStepB</c>
        /// keeps memory's copy for points of trees committed in memory, the loaded copy for every
        /// other point, and both sides' session-scoped points
        /// (<c>InSessionStagedStateHandoff.MergeRewindPointsByOwner</c>).</summary>
        OwnerPartition,
        /// <summary>Rows after the load's cutoff are removed.</summary>
        Prune,
        /// <summary>The state is emptied or nulled.</summary>
        Clear,
        /// <summary>The load leaves the state as it is: no save copy is read and nothing reconciles
        /// it (the reason says when the cell is not reachable at all).</summary>
        Keep,
        /// <summary>The in-memory state survives, minus what the cancelled flight added: the
        /// vessel name decisions a stock rename made inside the reverted flight (or the
        /// discarded Re-Fly attempt) are undone, newest first, after the revert detector ran
        /// (<c>VesselNameStore.UndoCurrentFlightEpoch</c>; design-vessel-and-mission-names.md
        /// 7.6, ruling 5); and, on a stock revert, the unrecorded departures the reverted flight
        /// noted (<c>UnrecordedDepartures.RevertToFlightEntry</c>: back to the set the revert
        /// target held at its flight entry, owner ruling O2); and the dock marks of a docking the
        /// load undid (<c>ParsekScenario.ClearDockMarksUndoneByLoad</c>).</summary>
        MemoryUndoRevertedFlight,
        /// <summary>What memory knows and what the loaded save knows, together.</summary>
        Union,
    }

    /// <summary>
    /// One cell of the policy table. <see cref="Action"/> is what the code does TODAY, so a
    /// consumer can switch on it without changing behaviour. <see cref="KnownGapTodoId"/> is
    /// non-null when today's behaviour is a filed defect: the fix flips <see cref="Action"/> to
    /// the target and drops the id. <see cref="Reason"/> names the owning code by method and
    /// any runtime condition that further gates the action.
    /// </summary>
    internal readonly struct LoadReconcileDecision : IEquatable<LoadReconcileDecision>
    {
        internal readonly LoadReconcileAction Action;
        internal readonly string KnownGapTodoId;
        internal readonly string Reason;

        internal LoadReconcileDecision(LoadReconcileAction action, string knownGapTodoId, string reason)
        {
            Action = action;
            KnownGapTodoId = knownGapTodoId;
            Reason = reason;
        }

        internal bool IsKnownGap => KnownGapTodoId != null;

        public bool Equals(LoadReconcileDecision other)
        {
            return Action == other.Action
                && string.Equals(KnownGapTodoId, other.KnownGapTodoId, StringComparison.Ordinal)
                && string.Equals(Reason, other.Reason, StringComparison.Ordinal);
        }

        public override bool Equals(object obj)
        {
            return obj is LoadReconcileDecision other && Equals(other);
        }

        public override int GetHashCode()
        {
            unchecked
            {
                int h = (int)Action;
                h = h * 397 ^ (KnownGapTodoId?.GetHashCode() ?? 0);
                h = h * 397 ^ (Reason?.GetHashCode() ?? 0);
                return h;
            }
        }

        public override string ToString()
        {
            return Action + (KnownGapTodoId != null ? " [gap " + KnownGapTodoId + "]" : "")
                + ": " + (Reason ?? "");
        }
    }

    /// <summary>A file that calls <c>GamePersistence.LoadGame(</c>, and what its loads classify as.</summary>
    internal readonly struct KnownLoadInitiator
    {
        internal readonly int CallCount;
        internal readonly IReadOnlyList<EarlyLoadKind> Kinds;
        internal readonly string Note;

        internal KnownLoadInitiator(int callCount, EarlyLoadKind[] kinds, string note)
        {
            CallCount = callCount;
            Kinds = kinds;
            Note = note;
        }
    }

    /// <summary>
    /// The load-kind x state-category policy for <see cref="ParsekScenario.OnLoad"/>: where each
    /// listed piece of Parsek state comes from on each kind of load, as the code does it today,
    /// lives in <see cref="Decide"/>. Pure: no Unity or KSP calls. <c>LoadReconcilePolicyTests</c>
    /// pins the table shape, the classifiers and the known-gap ids against the todo file;
    /// <c>LoadReconcileWiringGateTests</c> pins the declared <c>GamePersistence.LoadGame(</c> call
    /// sites, the node names of the two staging methods, and where OnLoad classifies relative to
    /// named steps. A state category with no staging node, or a load that reuses a declared
    /// initiator, is not caught mechanically.
    /// </summary>
    internal static class LoadReconcilePolicy
    {
        internal const string LogTag = "LoadPolicy";

        /// <summary>
        /// Every node name <c>ParsekScenario.LoadRewindStagingState</c> reads or
        /// <c>SaveRewindStagingState</c> writes, with the category that owns it.
        /// </summary>
        internal static readonly IReadOnlyDictionary<string, LoadStateCategory> StagingNodeCategories =
            new Dictionary<string, LoadStateCategory>(StringComparer.Ordinal)
            {
                { "REWIND_POINTS", LoadStateCategory.RewindPoints },
                { "RECORDING_SUPERSEDES", LoadStateCategory.SupersedeRows },
                { "RECORDING_REWIND_RETIREMENTS", LoadStateCategory.RewindRetirements },
                { "LEDGER_TOMBSTONES", LoadStateCategory.LedgerTombstones },
                { ReFlySessionMarker.NodeName, LoadStateCategory.ReFlyMarker },
                { MergeJournal.NodeName, LoadStateCategory.MergeJournal },
                { StockActionIntentMarker.NodeName, LoadStateCategory.StockActionIntent },
                { SwitchSegmentSession.NodeName, LoadStateCategory.SwitchSegmentSession },
                { TestBatchMarker.NodeName, LoadStateCategory.TestBatchMarker },
            };

        /// <summary>
        /// Every file under <c>Source/Parsek</c> (repo-relative to it, forward slashes) that calls
        /// <c>GamePersistence.LoadGame(</c>, with the number of real calls (comments and string
        /// literals excluded) and the early kinds its loads classify as.
        /// </summary>
        internal static readonly IReadOnlyDictionary<string, KnownLoadInitiator> KnownLoadInitiators =
            new Dictionary<string, KnownLoadInitiator>(StringComparer.Ordinal)
            {
                {
                    "ParsekScenario.cs",
                    new KnownLoadInitiator(1, new[] { EarlyLoadKind.Cold },
                        "DeferredReloadAfterTestBatchCrashReconcile; PrepareInMemoryStateForTestBatchCrashReload set initialLoadDone=false first")
                },
                {
                    "RewindLauncher.cs",
                    new KnownLoadInitiator(1, new[] { EarlyLoadKind.PlainRewind },
                        "ExecuteRewindSaveLoad (Rewind-to-Launch, Warp-to-game-start); the rewind context is armed before the load")
                },
                {
                    "RewindInvoker.cs",
                    new KnownLoadInitiator(1, new[] { EarlyLoadKind.ReFlyStart },
                        "StartInvoke; RewindInvokeContext.Pending is set before the load")
                },
                {
                    "RevertInterceptor.cs",
                    new KnownLoadInitiator(1, new[] { EarlyLoadKind.DiscardReFly },
                        "DiscardReFlyHandler via TryLoadGameAndAssign; arms DiscardReFlyLoadIntent after a successful load")
                },
                {
                    "LogIO/NewSaveStarter.cs",
                    new KnownLoadInitiator(1, new[] { EarlyLoadKind.InSession, EarlyLoadKind.Cold },
                        "LoadSave, the load step of the load-and-start route; its one caller is the LoadGame "
                        + "seam verb (TestCommands/ParsekTestCommandAddon.cs); Cold when save= names another "
                        + "save folder (DetectSaveFolderChange) "
                        + "or when the verb announces the load as the player's (playerLoad=true fires "
                        + "onGameStatePostLoad, a save-file load)")
                },
                {
                    "Controllers/CheatTeleportTestMode.cs",
                    new KnownLoadInitiator(1, new[] { EarlyLoadKind.InSession },
                        "the teleport test mode's entry reload of its return save (design-teleport-test-mode.md 4); "
                        + "the entry intent is armed before the flight start and that OnLoad goes inert off the "
                        + "timeline before it classifies")
                },
                {
                    "InGameTests/Helpers/QuickloadResumeHelpers.cs",
                    new KnownLoadInitiator(2, new[] { EarlyLoadKind.InSession, EarlyLoadKind.Cold },
                        "in-game quickload helpers; Cold after PrepareForIsolatedBatchFlightBaselineRestore (batch baseline restore)")
                },
                {
                    "InGameTests/RaceSaveLockInGameTests.cs",
                    new KnownLoadInitiator(1, new[] { EarlyLoadKind.InSession },
                        "reads a locked race save to check that stock opens or refuses it; the loaded game is never "
                        + "started, so no OnLoad runs (InSession is what a start of it would be)")
                },
            };

        /// <summary>
        /// Every file under <c>Source/Parsek</c> that calls <c>FlightDriver.StartAndFocusVessel(</c>
        /// (a flight start from a <c>Game</c> or a save file name, which loads the game the way a
        /// <c>LoadGame</c> does), with its real call count and the early kinds its loads classify as.
        /// </summary>
        internal static readonly IReadOnlyDictionary<string, KnownLoadInitiator> KnownFlightStartInitiators =
            new Dictionary<string, KnownLoadInitiator>(StringComparer.Ordinal)
            {
                {
                    "Controllers/ParsekScenario.cs",
                    new KnownLoadInitiator(1, new[] { EarlyLoadKind.Cold },
                        "the batch crash reconcile's FLIGHT reload of the game its LoadGame read")
                },
                {
                    "Rewind/RewindInvoker.cs",
                    new KnownLoadInitiator(1, new[] { EarlyLoadKind.ReFlyStart },
                        "StartInvoke's FLIGHT start of the rewind point's game; RewindInvokeContext.Pending is set before it")
                },
                {
                    "TestCommands/ParsekTestCommandAddon.cs",
                    new KnownLoadInitiator(1, new[] { EarlyLoadKind.InSession, EarlyLoadKind.Cold },
                        "the LoadGame seam verb's FLIGHT start of the game it loaded (its LoadGame row's kinds)")
                },
                {
                    "InGameTests/Helpers/QuickloadResumeHelpers.cs",
                    new KnownLoadInitiator(1, new[] { EarlyLoadKind.InSession, EarlyLoadKind.Cold },
                        "the in-game quickload helpers' FLIGHT start of the game their LoadGame read")
                },
                {
                    "Controllers/CheatTeleportTestMode.cs",
                    new KnownLoadInitiator(1, new[] { EarlyLoadKind.InSession },
                        "the teleport test mode's FLIGHT start of its return save on the active vessel, stock "
                        + "quickload's shape; the load goes inert off the timeline (its LoadGame row)")
                },
                {
                    "Controllers/RewatchSession.cs",
                    new KnownLoadInitiator(1, new[] { EarlyLoadKind.InSession },
                        "Mission Rewatch's flight start at the rewound Space Center (design-mission-rewatch.md 5.3): "
                        + "the rewound game with the drone added at index 0; InSessionOther, and its OnLoad re-sets "
                        + "the drone identity right after CameraDroneIdentity.ClearOnLoad")
                },
            };

        // ------------------------------------------------------------------
        // Classification
        // ------------------------------------------------------------------

        /// <summary>
        /// Prologue classification, in OnLoad's own precedence: the cold branch runs whenever
        /// <c>initialLoadDone</c> is false; the in-session branch returns through
        /// <c>HandleRewindOnLoad</c> before the Re-Fly post-load dispatch while rewinding; the Re-Fly
        /// post-load dispatch runs whatever else the load is. A load of a save file stock announced
        /// (<paramref name="saveFileLoadPending"/>, <see cref="SaveFileLoadIntent"/>) that is not a
        /// revert (<paramref name="revertPending"/>: <c>RevertDetector</c> armed, read without
        /// consuming it; stock fires the save-file event inside a revert too) classifies Cold after
        /// the rewind, Re-Fly start and Discard Re-fly checks (design-load-restores-the-save.md 4.1);
        /// OnLoad then sets <c>initialLoadDone</c> false so the cold branch runs. A rewind or a Re-Fly
        /// invoke whose own load finds <c>initialLoadDone</c> false (no initiator produces it; only a
        /// cold load that threw earlier leaves the flag false) classifies Cold, and the save-scoped
        /// reset then clears its context as stale (GC1-SAVE-SCOPED-STATE-LEFTOVERS), so neither the
        /// prologue's rewind carry nor the cold path's Re-Fly dispatch runs for it.
        /// </summary>
        internal static EarlyLoadKind ClassifyEarly(
            bool initialLoadDone, bool isRewinding, bool reFlyInvokePending, bool discardReFlyPending,
            bool saveFileLoadPending, bool revertPending)
        {
            if (!initialLoadDone) return EarlyLoadKind.Cold;
            if (isRewinding) return EarlyLoadKind.PlainRewind;
            if (reFlyInvokePending) return EarlyLoadKind.ReFlyStart;
            if (discardReFlyPending) return EarlyLoadKind.DiscardReFly;
            if (saveFileLoadPending && !revertPending) return EarlyLoadKind.Cold;
            return EarlyLoadKind.InSession;
        }

        internal const string ColdReasonBoot = "boot";
        internal const string ColdReasonMainMenu = "main-menu";
        internal const string ColdReasonFolderChange = "folder-change";
        internal const string ColdReasonSaveFile = "save-file";
        internal const string ColdReasonBatch = "batch";
        /// <summary>
        /// Mission Rewatch's return (design-mission-rewatch.md 6.3): the cold load of the
        /// restored save into the Space Center, armed by <c>ParsekScenario.ArmColdReturnForRewatch</c>.
        /// </summary>
        internal const string ColdReasonRewatchReturn = "rewatch-return";
        /// <summary>
        /// The teleport test mode's return (design-teleport-test-mode.md 5): an unmarked save
        /// loaded in the save folder that is off the Parsek timeline, armed by
        /// <c>ParsekScenario.ArmColdReturnForOffTimelineExit</c>.
        /// </summary>
        internal const string ColdReasonOffTimelineReturn = "off-timeline-return";

        /// <summary>Every value <see cref="ResolveColdReason"/> returns for a Cold load.</summary>
        internal static readonly IReadOnlyList<string> ColdReasons = new[]
        {
            ColdReasonBoot, ColdReasonMainMenu, ColdReasonFolderChange, ColdReasonSaveFile, ColdReasonBatch,
            ColdReasonRewatchReturn, ColdReasonOffTimelineReturn,
        };

        /// <summary>
        /// Pure: why a load is Cold, or null for any other kind. A Cold load that found
        /// <c>initialLoadDone</c> true at classification is a save-file load (the only rule that
        /// classifies Cold past it). Otherwise: the first cold load of the process is the boot; a
        /// load after the main-menu transition finds no previous folder
        /// (<c>OnMainMenuTransition</c> nulls it); a different folder is a folder change
        /// (<c>DetectSaveFolderChange</c>); anything else re-armed the cold path in process (the
        /// in-game test batch's baseline restore or crash reconcile).
        /// </summary>
        /// <remarks>
        /// <paramref name="rewatchReturnArmed"/> is Mission Rewatch's armed cold return
        /// (design-mission-rewatch.md 6.3): a Cold load the rewatch armed is
        /// <see cref="ColdReasonRewatchReturn"/> (its arm resets initialLoadDone and the previous
        /// folder, which would otherwise read main-menu). <paramref name="offTimelineReturnArmed"/>
        /// is the teleport test mode's armed return (design-teleport-test-mode.md 5), read the
        /// same way as <see cref="ColdReasonOffTimelineReturn"/>.
        /// </remarks>
        internal static string ResolveColdReason(
            EarlyLoadKind early, bool initialLoadDoneAtClassify,
            int coldLoadsBefore, string saveFolderBeforeDetect, string currentSaveFolder,
            bool rewatchReturnArmed = false, bool offTimelineReturnArmed = false)
        {
            if (early != EarlyLoadKind.Cold)
                return null;
            if (initialLoadDoneAtClassify)
                return ColdReasonSaveFile;
            if (rewatchReturnArmed)
                return ColdReasonRewatchReturn;
            if (offTimelineReturnArmed)
                return ColdReasonOffTimelineReturn;
            if (coldLoadsBefore <= 0)
                return ColdReasonBoot;
            if (saveFolderBeforeDetect == null)
                return ColdReasonMainMenu;
            if (!string.Equals(saveFolderBeforeDetect, currentSaveFolder, StringComparison.Ordinal))
                return ColdReasonFolderChange;
            return ColdReasonBatch;
        }

        /// <summary>
        /// Splits an in-session load once the revert detector has run; every other early kind
        /// is already final. A revert wins over the clock signal because the revert branch owns
        /// the load (<c>ShouldRunQuickloadDiscard</c> refuses on a revert). A ReFlyStart or
        /// DiscardReFly load keeps its kind even when the in-session branch reads isRevert (a
        /// revert kind <c>RevertDetector</c> still holds because its own load never reached the
        /// in-session branch), so the revert branch keeps keying on isRevert, not on this kind.
        /// </summary>
        internal static LoadKind ClassifyRefined(
            EarlyLoadKind early, bool isRevert, bool isFlightToFlight, bool utWentBackwards)
        {
            if (early != EarlyLoadKind.InSession)
                return ToLoadKind(early);
            if (isRevert) return LoadKind.StockRevert;
            if (isFlightToFlight && utWentBackwards) return LoadKind.QuickloadFlight;
            return LoadKind.InSessionOther;
        }

        /// <summary>The refined kind of an early kind that needs no refinement.</summary>
        internal static LoadKind ToLoadKind(EarlyLoadKind early)
        {
            switch (early)
            {
                case EarlyLoadKind.Cold: return LoadKind.Cold;
                case EarlyLoadKind.PlainRewind: return LoadKind.PlainRewind;
                case EarlyLoadKind.ReFlyStart: return LoadKind.ReFlyStart;
                case EarlyLoadKind.DiscardReFly: return LoadKind.DiscardReFly;
                case EarlyLoadKind.InSession:
                    throw new ArgumentException(
                        "InSession needs ClassifyRefined: the revert detector decides the kind", nameof(early));
            }
            throw new ArgumentOutOfRangeException(nameof(early), early, "unknown EarlyLoadKind");
        }

        /// <summary>The once-per-load classification line (logged under <see cref="LogTag"/>).
        /// <paramref name="coldReason"/> is null for a non-Cold load; <paramref name="saveFileLoad"/>
        /// is whether this load consumed a live save-file intent, with its frame age
        /// (<paramref name="intentAgeFrames"/>, -1 when none) and the loaded game's UT
        /// (<paramref name="intentNodeUT"/>, NaN when none).</summary>
        internal static string FormatClassificationLine(
            EarlyLoadKind early, LoadKind refined, string scene,
            bool initialLoadDone, bool rewinding, bool reFlyInvoke, string discardReFlyTarget,
            string handoff, string coldReason, bool saveFileLoad, bool revertPending,
            int intentAgeFrames, double intentNodeUT)
        {
            return "Load classified: early=" + early
                + " refined=" + refined
                + " scene=" + (string.IsNullOrEmpty(scene) ? "<none>" : scene)
                + " initialLoadDone=" + (initialLoadDone ? "true" : "false")
                + " rewinding=" + (rewinding ? "true" : "false")
                + " reFlyInvoke=" + (reFlyInvoke ? "true" : "false")
                + " discardReFly=" + (string.IsNullOrEmpty(discardReFlyTarget) ? "none" : discardReFlyTarget)
                + " handoff=" + (string.IsNullOrEmpty(handoff) ? "absent" : handoff)
                + " coldReason=" + (string.IsNullOrEmpty(coldReason) ? "none" : coldReason)
                + " saveFileLoad=" + (saveFileLoad ? "true" : "false")
                + " revertPending=" + (revertPending ? "true" : "false")
                + " intentAgeFrames=" + intentAgeFrames.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + " nodeUT=" + (double.IsNaN(intentNodeUT) || double.IsInfinity(intentNodeUT)
                    ? "NaN"
                    : intentNodeUT.ToString("F2", System.Globalization.CultureInfo.InvariantCulture));
        }

        // ------------------------------------------------------------------
        // The saveStamp canary (design 4.1)
        // ------------------------------------------------------------------

        /// <summary>The Parsek-node key OnSave writes a fresh stamp under.</summary>
        internal const string SaveStampKey = "saveStamp";

        /// <summary>
        /// Pure: the loads the canary checks. Only the two in-session kinds that read a node the
        /// previous OnSave wrote: a stock revert reads the launch or prelaunch snapshot (an older
        /// stamp by design), every other kind is not an in-session read of the last save.
        /// </summary>
        internal static bool ShouldCheckSaveStamp(LoadKind refined)
        {
            return refined == LoadKind.InSessionOther || refined == LoadKind.QuickloadFlight;
        }

        /// <summary>
        /// Pure: true when a checked load read a node stamped by a save this process did not
        /// write last. Silent when either side has no stamp (a save from an older build, or no
        /// OnSave yet in this process). Never reclassifies: the canary finds unannounced loads.
        /// </summary>
        internal static bool IsForeignSaveStamp(string loadedStamp, string lastWrittenStamp)
        {
            if (string.IsNullOrEmpty(loadedStamp) || string.IsNullOrEmpty(lastWrittenStamp))
                return false;
            return !string.Equals(loadedStamp, lastWrittenStamp, StringComparison.Ordinal);
        }

        /// <summary>The canary's Warn text.</summary>
        internal static string FormatForeignSaveStampWarning(
            LoadKind refined, string scene, string loadedStamp, string lastWrittenStamp)
        {
            return "In-session load read a save this session did not just write: stamp=" + (loadedStamp ?? "<none>")
                + " lastWritten=" + (lastWrittenStamp ?? "<none>")
                + " refined=" + refined
                + " scene=" + (string.IsNullOrEmpty(scene) ? "<none>" : scene)
                + " (no stock save-file load was announced; the load keeps the in-session path)";
        }

        // ------------------------------------------------------------------
        // Decisions
        // ------------------------------------------------------------------

        /// <summary>
        /// The categories OnLoad consumes in its prologue (<c>LoadCrewAndGroupState</c>,
        /// <c>LoadRewindStagingState</c> and the rewind carries), before the revert detector runs,
        /// and the race mark, which another scenario module's OnLoad reads without any load kind.
        /// </summary>
        internal static bool IsConsumedEarly(LoadStateCategory category)
        {
            switch (category)
            {
                case LoadStateCategory.SupersedeRows:
                case LoadStateCategory.RewindRetirements:
                case LoadStateCategory.LedgerTombstones:
                case LoadStateCategory.MergeJournal:
                case LoadStateCategory.RewindPoints:
                case LoadStateCategory.ReFlyMarker:
                case LoadStateCategory.TestBatchMarker:
                case LoadStateCategory.SwitchSegmentSession:
                case LoadStateCategory.StockActionIntent:
                case LoadStateCategory.CrewReplacements:
                case LoadStateCategory.KerbalSlots:
                case LoadStateCategory.GroupHierarchy:
                case LoadStateCategory.StockPoolReference:
                case LoadStateCategory.RewindVesselHolds:
                case LoadStateCategory.LedgerHeldWindow:
                case LoadStateCategory.PlaybackReplayScope:
                case LoadStateCategory.RemovedReplayFlags:
                case LoadStateCategory.ShipyardBuilds:
                case LoadStateCategory.AwayDrives:
                case LoadStateCategory.RescueAcceptDeferrals:
                case LoadStateCategory.RaceLink:
                case LoadStateCategory.RaceSharedMark:
                case LoadStateCategory.RaceFacts:
                case LoadStateCategory.AlarmShips:
                case LoadStateCategory.DamagedShips:
                case LoadStateCategory.LoopRuns:
                    return true;
                case LoadStateCategory.UntaggedLedgerRowsAfterCutoff:
                case LoadStateCategory.PendingScience:
                case LoadStateCategory.Routes:
                case LoadStateCategory.Missions:
                case LoadStateCategory.Milestones:
                case LoadStateCategory.VesselNames:
                case LoadStateCategory.UnrecordedDepartures:
                case LoadStateCategory.RestoredWorldCarry:
                case LoadStateCategory.LiveOnlyLedgerRows:
                case LoadStateCategory.UninstallGapDetection:
                case LoadStateCategory.DockSupersedeMarks:
                case LoadStateCategory.VesselEndedRows:
                    return false;
            }
            throw new ArgumentOutOfRangeException(nameof(category), category, "unknown LoadStateCategory");
        }

        /// <summary>
        /// The decision for an early kind. <see cref="EarlyLoadKind.InSession"/> answers with the
        /// decision all three refined in-session kinds share, and throws when they differ (a
        /// consumer that runs before the revert detector could not pick the right one).
        /// </summary>
        internal static LoadReconcileDecision DecideEarly(EarlyLoadKind early, LoadStateCategory category)
        {
            if (early != EarlyLoadKind.InSession)
                return Decide(ToLoadKind(early), category);

            var revert = Decide(LoadKind.StockRevert, category);
            var quickload = Decide(LoadKind.QuickloadFlight, category);
            var other = Decide(LoadKind.InSessionOther, category);
            if (!revert.Equals(quickload) || !revert.Equals(other))
            {
                throw new InvalidOperationException(
                    "LoadReconcilePolicy.DecideEarly: the refined in-session kinds disagree on "
                    + category + " (StockRevert=" + revert + "; QuickloadFlight=" + quickload
                    + "; InSessionOther=" + other + "); it cannot be decided before the revert detector runs");
            }
            return revert;
        }

        /// <summary>
        /// Today's decision for one (kind, category) cell. Exhaustive: an unknown kind or
        /// category throws <see cref="ArgumentOutOfRangeException"/>.
        /// </summary>
        internal static LoadReconcileDecision Decide(LoadKind kind, LoadStateCategory category)
        {
            switch (category)
            {
                case LoadStateCategory.SupersedeRows:
                case LoadStateCategory.RewindRetirements:
                case LoadStateCategory.LedgerTombstones:
                    return DecideStagedList(kind, category);
                case LoadStateCategory.MergeJournal: return DecideMergeJournal(kind);
                case LoadStateCategory.RewindPoints: return DecideRewindPoints(kind);
                case LoadStateCategory.ReFlyMarker: return DecideReFlyMarker(kind);
                case LoadStateCategory.TestBatchMarker: return DecideTestBatchMarker(kind);
                case LoadStateCategory.SwitchSegmentSession: return DecideSwitchSegmentSession(kind);
                case LoadStateCategory.StockActionIntent: return DecideStockActionIntent(kind);
                case LoadStateCategory.UntaggedLedgerRowsAfterCutoff: return DecideUntaggedLedgerRows(kind);
                case LoadStateCategory.PendingScience: return DecidePendingScience(kind);
                case LoadStateCategory.Routes: return DecideRoutes(kind);
                case LoadStateCategory.CrewReplacements: return DecideCrewReplacements(kind);
                case LoadStateCategory.KerbalSlots: return DecideKerbalSlots(kind);
                case LoadStateCategory.GroupHierarchy: return DecideGroupHierarchy(kind);
                case LoadStateCategory.Missions: return DecideMissions(kind);
                case LoadStateCategory.Milestones: return DecideMilestones(kind);
                case LoadStateCategory.VesselNames: return DecideVesselNames(kind);
                case LoadStateCategory.StockPoolReference: return DecideStockPoolReference(kind);
                case LoadStateCategory.RewindVesselHolds: return DecideRewindVesselHolds(kind);
                case LoadStateCategory.LedgerHeldWindow: return DecideLedgerHeldWindow(kind);
                case LoadStateCategory.PlaybackReplayScope: return DecidePlaybackReplayScope(kind);
                case LoadStateCategory.RemovedReplayFlags: return DecideRemovedReplayFlags(kind);
                case LoadStateCategory.ShipyardBuilds: return DecideShipyardBuilds(kind);
                case LoadStateCategory.AwayDrives: return DecideAwayDrives(kind);
                case LoadStateCategory.RescueAcceptDeferrals: return DecideRescueAcceptDeferrals(kind);
                case LoadStateCategory.AlarmShips: return DecideAlarmShips(kind);
                case LoadStateCategory.DamagedShips: return DecideDamagedShips(kind);
                case LoadStateCategory.LoopRuns: return DecideLoopRuns(kind);
                case LoadStateCategory.UnrecordedDepartures: return DecideUnrecordedDepartures(kind);
                case LoadStateCategory.RestoredWorldCarry: return DecideRestoredWorldCarry(kind);
                case LoadStateCategory.LiveOnlyLedgerRows: return DecideLiveOnlyLedgerRows(kind);
                case LoadStateCategory.UninstallGapDetection: return DecideUninstallGapDetection(kind);
                case LoadStateCategory.RaceLink: return DecideRaceLink(kind);
                case LoadStateCategory.RaceSharedMark: return DecideRaceSharedMark(kind);
                case LoadStateCategory.RaceFacts: return DecideRaceFacts(kind);
                case LoadStateCategory.DockSupersedeMarks: return DecideDockSupersedeMarks(kind);
                case LoadStateCategory.VesselEndedRows: return DecideVesselEndedRows(kind);
            }
            throw new ArgumentOutOfRangeException(nameof(category), category, "unknown LoadStateCategory");
        }

        private static LoadReconcileDecision Today(LoadReconcileAction action, string reason)
        {
            return new LoadReconcileDecision(action, null, reason);
        }

        private static LoadReconcileDecision Gap(LoadReconcileAction action, string todoId, string reason)
        {
            return new LoadReconcileDecision(action, todoId, reason);
        }

        private static ArgumentOutOfRangeException UnknownKind(LoadKind kind)
        {
            return new ArgumentOutOfRangeException(nameof(kind), kind, "unknown LoadKind");
        }

        /// <summary>
        /// Appended to every QuickloadFlight cell the prologue does not consume (the shared early
        /// cells say it on the enum member): stock F9 is a save-file load and classifies Cold
        /// (design-load-restores-the-save.md 4.1), so the column documents a load no stock path
        /// announced. Phase 3 deletes the mechanisms only this column reaches.
        /// </summary>
        internal const string QuickloadFlightUnreachedByStockF9 =
            " [QuickloadFlight is no longer produced by stock F9, a save-file load that classifies Cold: only a "
            + "FLIGHT to FLIGHT load with the clock backwards that no stock path announced reaches it]";

        /// <summary>Appended to the InSessionOther cells that once served an F9 at the Space Center or
        /// into a flight quicksave from the Space Center.</summary>
        internal const string InSessionOtherNoStockLoad =
            " [stock F9 and the pause-menu Load classify Cold now: only a scene change, a vessel-switch reload, "
            + "Tracking Station Fly or a load no stock path announced reaches this cell]";

        private static LoadReconcileDecision QuickloadOnly(LoadReconcileAction action, string reason)
        {
            return new LoadReconcileDecision(action, null, reason + QuickloadFlightUnreachedByStockF9);
        }

        private static LoadReconcileDecision InSessionOtherOnly(LoadReconcileAction action, string reason)
        {
            return new LoadReconcileDecision(action, null, reason + InSessionOtherNoStockLoad);
        }

        private const string StagingFromNode =
            "ParsekScenario.LoadRewindStagingState installs the loaded node's copy";
        private const string InSessionHandoffInstalls =
            "ParsekScenario.ApplyInSessionStagedStateHandoffStepA installs the copy the previous scenario "
            + "instance handed off when it was torn down (InSessionStagedStateHandoff, captured in OnDestroy) "
            + "over the loaded node's, as committed recordings and the ledger stay in memory too";
        private const string BundleRestores =
            "RewindInvoker.ConsumePostLoad -> ReconciliationBundle.Restore replaces the loaded copy with the pre-invoke capture";
        private const string SweepValidates =
            StagingFromNode + "; LoadTimeSweep.Run (MarkerValidator) validates it against memory";

        private static LoadReconcileDecision DecideStagedList(LoadKind kind, LoadStateCategory category)
        {
            switch (kind)
            {
                case LoadKind.Cold:
                    return Today(LoadReconcileAction.Save, StagingFromNode);
                case LoadKind.PlainRewind:
                    return Today(LoadReconcileAction.RewindCarry,
                        "RewindCarry.ReinstallRewindCarriedStagedListsAfterLoad");
                case LoadKind.ReFlyStart:
                    return Today(LoadReconcileAction.Bundle, BundleRestores);
                case LoadKind.DiscardReFly:
                case LoadKind.StockRevert:
                case LoadKind.QuickloadFlight:
                case LoadKind.InSessionOther:
                    return Today(LoadReconcileAction.Memory,
                        InSessionHandoffInstalls + " (RewindCarry.MergeCarriedStagedList)");
            }
            throw UnknownKind(kind);
        }

        private static LoadReconcileDecision DecideMergeJournal(LoadKind kind)
        {
            switch (kind)
            {
                case LoadKind.Cold:
                    return Today(LoadReconcileAction.Save, StagingFromNode);
                case LoadKind.PlainRewind:
                    return Today(LoadReconcileAction.RewindCarry,
                        "RewindCarry.ReinstallRewindCarriedStagedListsAfterLoad, when ShouldCarryMergeJournal "
                        + "(capture null or Complete); otherwise the loaded journal stands");
                case LoadKind.ReFlyStart:
                    return Today(LoadReconcileAction.Bundle, BundleRestores);
                case LoadKind.DiscardReFly:
                    return Today(LoadReconcileAction.Memory,
                        InSessionHandoffInstalls + "; DiscardReFlyHandler nulled it, so none (ShouldCarryMergeJournal)");
                case LoadKind.StockRevert:
                case LoadKind.QuickloadFlight:
                case LoadKind.InSessionOther:
                    return Today(LoadReconcileAction.Memory,
                        InSessionHandoffInstalls + " when memory's is null or Complete (RewindCarry.ShouldCarryMergeJournal); "
                        + "an in-flight one keeps the loaded journal with a Warn");
            }
            throw UnknownKind(kind);
        }

        private static LoadReconcileDecision DecideRewindPoints(LoadKind kind)
        {
            switch (kind)
            {
                case LoadKind.Cold:
                    return Today(LoadReconcileAction.Save, StagingFromNode);
                case LoadKind.PlainRewind:
                    return Today(LoadReconcileAction.RewindCarry,
                        "RewindCarry.ReinstallRewindCarriedRewindPointsAfterLoad");
                case LoadKind.ReFlyStart:
                    return Today(LoadReconcileAction.Bundle, BundleRestores);
                case LoadKind.DiscardReFly:
                case LoadKind.StockRevert:
                case LoadKind.QuickloadFlight:
                case LoadKind.InSessionOther:
                    return Today(LoadReconcileAction.OwnerPartition,
                        "ParsekScenario.ApplyInSessionStagedStateHandoffStepB, after the active-tree detach: memory's "
                        + "copy for points of trees committed in memory (DiscardReFlyHandler's origin-RP promotion "
                        + "included), the loaded copy for the resumed or reverted flight's and unknown owners' points "
                        + "(their quicksave files stay, owner ruling OQ-3; a stock revert deletes the reverted flight's files "
                        + "unless a save still names them, owner ruling 2026-11-21), both sides' session-scoped points "
                        + "(LoadTimeSweep.Run then spares or purges them against the marker)");
            }
            throw UnknownKind(kind);
        }

        private static LoadReconcileDecision DecideReFlyMarker(LoadKind kind)
        {
            switch (kind)
            {
                case LoadKind.Cold:
                    return Today(LoadReconcileAction.Save, SweepValidates);
                case LoadKind.PlainRewind:
                    return Today(LoadReconcileAction.Clear,
                        "ParsekScenario.HandleRewindOnLoad -> ClearActiveReFlyMarkerForPlainRewind");
                case LoadKind.ReFlyStart:
                    return Today(LoadReconcileAction.Bundle,
                        BundleRestores + ", then RewindInvoker.ConsumePostLoad writes the new session's marker");
                case LoadKind.DiscardReFly:
                    return Today(LoadReconcileAction.Memory,
                        InSessionHandoffInstalls + "; DiscardReFlyHandler cleared it, so step A clears the loaded one "
                        + "through ClearActiveReFlySessionMarker");
                case LoadKind.StockRevert:
                case LoadKind.QuickloadFlight:
                case LoadKind.InSessionOther:
                    return Today(LoadReconcileAction.Save, SweepValidates);
            }
            throw UnknownKind(kind);
        }

        private static LoadReconcileDecision DecideTestBatchMarker(LoadKind kind)
        {
            switch (kind)
            {
                case LoadKind.Cold:
                case LoadKind.PlainRewind:
                case LoadKind.ReFlyStart:
                case LoadKind.DiscardReFly:
                case LoadKind.StockRevert:
                case LoadKind.QuickloadFlight:
                case LoadKind.InSessionOther:
                    return Today(LoadReconcileAction.Save,
                        StagingFromNode + "; ParsekScenario.RunTestBatchCrashReconcile reads it (not on the rewind branch)");
            }
            throw UnknownKind(kind);
        }

        private const string SwitchSegmentSessionStaleDrop =
            ", then ParsekScenario.DropStaleLoadedSwitchSegmentSession (tail sweep) clears one whose segment "
            + "recording is committed and held by no live tree (todo REWIND-RESURRECTS-CLEARED-SWITCH-SESSION)";

        private static LoadReconcileDecision DecideSwitchSegmentSession(LoadKind kind)
        {
            switch (kind)
            {
                case LoadKind.PlainRewind:
                    return Today(LoadReconcileAction.Clear,
                        StagingFromNode + ", then ParsekScenario.DropStaleLoadedSwitchSegmentSession clears it "
                        + "at the end of the plain-rewind branch: the segment lies in the future the rewind leaves "
                        + "(todo REWIND-RESURRECTS-CLEARED-SWITCH-SESSION)");
                case LoadKind.Cold:
                case LoadKind.ReFlyStart:
                case LoadKind.DiscardReFly:
                case LoadKind.StockRevert:
                case LoadKind.QuickloadFlight:
                case LoadKind.InSessionOther:
                    return Today(LoadReconcileAction.Save, StagingFromNode + SwitchSegmentSessionStaleDrop);
            }
            throw UnknownKind(kind);
        }

        private static LoadReconcileDecision DecideStockActionIntent(LoadKind kind)
        {
            switch (kind)
            {
                case LoadKind.Cold:
                case LoadKind.PlainRewind:
                case LoadKind.ReFlyStart:
                case LoadKind.DiscardReFly:
                case LoadKind.StockRevert:
                case LoadKind.QuickloadFlight:
                case LoadKind.InSessionOther:
                    return Today(LoadReconcileAction.Save,
                        StagingFromNode + ", then ValidateLoadedStockActionIntentFreshness clears a stale one");
            }
            throw UnknownKind(kind);
        }

        private const string ColdSessionReset =
            "ParsekScenario.ResetSaveScopedSessionState forgets the store and its once-per-folder guard; ";
        private const string ColdGameStateReader = "ParsekScenario.LoadGameStateFromNodeOrFiles";
        private const string ColdFilesFallback =
            "a save without the node reads the external file as last written only when its own Parsek node "
            + "carries data (an older build); a save with no Parsek data reads nothing and starts empty "
            + "(DecideColdGameStateSource FreshStart)";

        private static LoadReconcileDecision DecideUntaggedLedgerRows(LoadKind kind)
        {
            switch (kind)
            {
                case LoadKind.Cold:
                    return Today(LoadReconcileAction.Keep,
                        "scene rule: LedgerOrchestrator.OnKspLoad -> Ledger.Reconcile never drops an untagged earning "
                        + "by UT (contract completions aside); outside FLIGHT / SPACECENTER / TRACKSTATION with a ready "
                        + "clock (UT > 0) it drops untagged spendings, contract lifecycle rows and other untagged rows past "
                        + "the clock; FLIGHT / SPACECENTER / TRACKSTATION, or a clock not yet ready, keep them all");
                case LoadKind.PlainRewind:
                    return Today(LoadReconcileAction.Keep,
                        "ParsekScenario.HandleRewindOnLoad retires nothing here (route events live in the route event log, "
                        + "Routes); the recalculation walks to the cutoff (live-only rows: LiveOnlyLedgerRows)");
                case LoadKind.ReFlyStart:
                    return Today(LoadReconcileAction.Bundle, BundleRestores);
                case LoadKind.DiscardReFly:
                    return Today(LoadReconcileAction.Keep,
                        "the revert prune runs only when the in-session branch reads isRevert (live-only rows: "
                        + "LiveOnlyLedgerRows)");
                case LoadKind.StockRevert:
                    return Today(LoadReconcileAction.Prune,
                        "ParsekScenario.OnLoad revert branch -> PruneRevertedFlightLedgerRows at ResolveRevertPruneCutoff "
                        + "(only rows added since the flight entry; the rows the entry held stay, O2), "
                        + "then LedgerOrchestrator.PruneRevertedFlightStrategyConversionRows "
                        + "for the reverted flight's tagged strategy conversion rows");
                case LoadKind.QuickloadFlight:
                    return QuickloadOnly(LoadReconcileAction.Keep, UntaggedRowsKept);
                case LoadKind.InSessionOther:
                    return InSessionOtherOnly(LoadReconcileAction.Keep, UntaggedRowsKept);
            }
            throw UnknownKind(kind);
        }

        private const string UntaggedRowsKept =
                        "no cutoff reconcile retires them: the in-memory ledger keeps every untagged row and the "
                        + "recalculation walks to the cutoff. A player's load back in time is a Cold save-file load whose "
                        + "ledger is the save's own (design-load-restores-the-save.md), so Phase 3 deleted the in-session "
                        + "retire of the untagged rows made after the save. Live-only rows (cheats, mission and mod "
                        + "income) have their own cell: LiveOnlyLedgerRows";

        // Owner rulings 2026-12-11 (todos CHEAT-REAPPLY-ON-TIMELINE-TRAVEL and
        // MOD-INCOME-KEEP-COUNT-ONCE): every live-only row is kept on Parsek's own time travel
        // and re-applied when the clock reaches it; mission and mod income is counted once
        // against a repeat of its reason (design 3.15 item 9).
        private const string LiveOnlyCheatsKept =
            "LiveOnlyIncome.DropAfterTimeTravelLoad -> ShouldDropOnLoad keeps every cheat row (reason Cheating: a "
            + "currency change, a debug-menu contract completion with its strategy legs, a Create kerbal hire) "
            + "after the loaded UT, re-applied by the recalculation when the clock reaches it (owner ruling "
            + "2026-12-11), and keeps mission and mod income after it the same way, counted once: the walk "
            + "credits the larger of what each timeline earned under its reason and currency "
            + "(LiveOnlyIncome.DecideAbsorb, owner ruling 2026-12-11 \"keep it, count it once\"); nothing is dropped";

        // A stock revert and a backwards in-session load undo only the cheats made after the
        // loaded state was saved (review of 9e5c19a4e7): judged by row id against what that
        // state held, never by UT, so a cheat an earlier rewind kept stays.
        private const string LiveOnlyDroppedCheatsHeldKept =
            "ParsekScenario.OnLoad in-session branch -> LiveOnlyIncome.DropAfterTimeTravelLoad at the loaded world "
            + "UT drops every cheat row and every mission or mod income row after it the loaded state did not hold "
            + "(ResolveRowsHeldByLoadedState: one made after that state was saved), except a debug-menu Create "
            + "kerbal a committed recording flew; a row it held (an earlier rewind kept it as committed "
            + "future) stays and is re-applied when the clock reaches it";

        private static LoadReconcileDecision DecideLiveOnlyLedgerRows(LoadKind kind)
        {
            switch (kind)
            {
                case LoadKind.Cold:
                    return Today(LoadReconcileAction.Save,
                        "the cold branch reads the save's own GAME_STATE/LEDGER (LedgerOrchestrator.OnKspLoad; none, "
                        + "an empty ledger, for a save with no Parsek data): a "
                        + "live-only row made after that save is not in it, one made before it is its own history "
                        + "(a cheat an earlier rewind kept as committed future included); "
                        + "StockShadowTakeBack.IsTimeTravelLoad(Cold) is false, so no live-only pass runs");
                case LoadKind.PlainRewind:
                    return Today(LoadReconcileAction.Keep,
                        "ParsekScenario plain-rewind branch at ResolvePlainRewindWorldUT -> " + LiveOnlyCheatsKept);
                case LoadKind.ReFlyStart:
                    return Today(LoadReconcileAction.Keep,
                        "ParsekScenario.OnLoad in-session branch, then again on the restored bundle "
                        + "(RewindInvoker.PostLoad -> LiveOnlyIncome.DropAfterReFlyBundleRestore): " + LiveOnlyCheatsKept);
                case LoadKind.DiscardReFly:
                    return Today(LoadReconcileAction.Keep,
                        "ParsekScenario.OnLoad in-session branch at the loaded world UT -> " + LiveOnlyCheatsKept
                        + "; a cheat or income row made before the Re-Fly start stays, as the difficulty settings carry (owner "
                        + "ruling Q1)");
                case LoadKind.StockRevert:
                    return Today(LoadReconcileAction.Prune,
                        LiveOnlyDroppedCheatsHeldKept + "; the held rows are the revert target's flight-entry rows, "
                        + "the set the revert prune (PruneRevertedFlightLedgerRows) keeps when it removes the "
                        + "reverted flight's untagged rows");
                case LoadKind.QuickloadFlight:
                    return QuickloadOnly(LoadReconcileAction.Prune,
                        LiveOnlyDroppedCheatsHeldKept + "; the held rows are the loaded save's own GAME_STATE/LEDGER");
                case LoadKind.InSessionOther:
                    return InSessionOtherOnly(LoadReconcileAction.Keep,
                        "not a time-travel load (StockShadowTakeBack.IsTimeTravelLoad is false): nothing is dropped");
            }
            throw UnknownKind(kind);
        }

        private static LoadReconcileDecision DecidePendingScience(LoadKind kind)
        {
            switch (kind)
            {
                case LoadKind.Cold:
                    return Today(LoadReconcileAction.Save,
                        ColdSessionReset + "the cold branch restores GAME_STATE/PENDING_SCIENCE ("
                        + ColdGameStateReader + "); a save without the node has none, a save with no Parsek "
                        + "data clears it (FreshStart)");
                case LoadKind.PlainRewind:
                    return Today(LoadReconcileAction.Keep, "the rewind branch does not touch it");
                case LoadKind.ReFlyStart:
                    return Today(LoadReconcileAction.Bundle,
                        BundleRestores + " (entries captured after the loaded UT are dropped)");
                case LoadKind.DiscardReFly:
                    return Today(LoadReconcileAction.Clear,
                        "RevertInterceptor.DiscardReFlyHandler, before its load, through the merge-dialog discard's "
                        + "session-state half (MergeDialog.EndDiscardedReFlySession)");
                case LoadKind.StockRevert:
                    return Today(LoadReconcileAction.Clear, "PendingTreeSlot.UnstashPendingTreeOnRevert, unconditionally");
                case LoadKind.QuickloadFlight:
                    return QuickloadOnly(LoadReconcileAction.Clear,
                        "ParsekScenario.DiscardStashedOnQuickload; skipped while the loaded save carries a Re-Fly marker "
                        + "(ShouldRunQuickloadDiscard)");
                case LoadKind.InSessionOther:
                    return InSessionOtherOnly(LoadReconcileAction.Keep, "the scene-change path does not touch it");
            }
            throw UnknownKind(kind);
        }

        private static LoadReconcileDecision DecideRoutes(LoadKind kind)
        {
            switch (kind)
            {
                case LoadKind.Cold:
                    return Today(LoadReconcileAction.Save,
                        "RouteStore.LoadRoutesFrom on the cold path replaces the routes, the route event log "
                        + "(ROUTE_EVENT_LOG) and the retired route cargo with the save's own PARSEK node's, then "
                        + "RevalidateSources; rows of the reserved route types in the save's ledger are kept verbatim as unreadable. "
                        + "A save a Discard Re-fly wrote and nothing replaced (SAVED_ROUTE_STATE) runs that load's reconcile "
                        + "on them (RouteLoadReconcile.ReconcileColdLoadAfterDiscard)");
                case LoadKind.PlainRewind:
                    return Today(LoadReconcileAction.ReconcileAtCutoff,
                        "ParsekScenario.HandleRewindOnLoad -> RouteLoadReconcile.ReconcileAtGoBackRewind: "
                        + "RouteEventLog.RetireFutureRouteActionsAtRewind + RouteRewindClassifier.ReconcileStoreAtRewind at "
                        + "the rewind save's own UT (before the lead-time windback; RewindAdjustedUT when no route copy "
                        + "was read), then each kept route takes its loop position, status, arms and endpoint vessels back from that save's route copy "
                        + "(read from the parsed save in RecordingStore.ExecuteRewindSaveLoad; the OnLoad node is "
                        + "persistent.sfs); a cutoff ahead of the clock becomes the route state floor "
                        + "(RouteStore.StateFloorUT) that saves carry until the clock passes it");
                case LoadKind.ReFlyStart:
                    return Today(LoadReconcileAction.Bundle,
                        BundleRestores + ", retires the captured route events after the loaded UT, and reconciles routes there "
                        + "(RouteRewindClassifier.ReconcileStoreAtRewind), "
                        + "raised to the route state floor the RP quicksave carries, then each kept route takes its "
                        + "loop position, status, arms and endpoint vessels back from the RP quicksave's own route copy (the OnLoad node)");
                case LoadKind.DiscardReFly:
                    return Today(LoadReconcileAction.ReconcileAtCutoff,
                        InSessionRouteReconcile + "; that copy, the floor and the event log are the ones the "
                        + "handler read from the rewind point's quicksave (DiscardReFlyLoadIntent), because the "
                        + "loaded file carries the abandoned session's Parsek node");
                case LoadKind.StockRevert:
                    return Today(LoadReconcileAction.ReconcileAtCutoff, InSessionRouteReconcile);
                case LoadKind.QuickloadFlight:
                    return QuickloadOnly(LoadReconcileAction.ReconcileAtCutoff, InSessionRouteReconcile);
                case LoadKind.InSessionOther:
                    return InSessionOtherOnly(LoadReconcileAction.ReconcileAtCutoff,
                        InSessionRouteReconcile + ", only when route state lies after the loaded save "
                        + "(a load no stock path announced); a forward or same-instant scene change finds none and "
                        + "touches nothing");
            }
            throw UnknownKind(kind);
        }

        private const string InSessionRouteReconcile =
            "ParsekScenario.OnLoad -> RouteLoadReconcile.ReconcileAtInSessionLoad, before the recalculation: "
            + "RouteEventLog.RetireFutureRouteActionsAtRewind + RouteRewindClassifier.ReconcileStoreAtRewind at the "
            + "loaded save's UT (a stock revert with no readable save clock: the revert prune's launch boundary), "
            + "raised to the route state floor the save carries (written inside a go-back rewind's lead-time "
            + "window, the outgoing node of a scene change in it included; such a save's load also retires the route "
            + "events in (its clock, floor] its own log does not hold and sends the routes its copy does not hold, "
            + "created after its clock, dormant), then each kept route takes its loop "
            + "position, status, arms and endpoint vessels back from the loaded save's own route copy";

        private const string CrewAndSlotsFromNode =
            "ParsekScenario.LoadCrewAndGroupState reads the loaded node";
        private const string CrewSkippedOnRewind =
            "ParsekScenario.LoadCrewAndGroupState returns early while rewinding";

        private static LoadReconcileDecision DecideCrewReplacements(LoadKind kind)
        {
            switch (kind)
            {
                case LoadKind.Cold:
                case LoadKind.DiscardReFly:
                case LoadKind.StockRevert:
                case LoadKind.QuickloadFlight:
                case LoadKind.InSessionOther:
                    return Today(LoadReconcileAction.Save,
                        CrewAndSlotsFromNode + " (CrewReservationManager.LoadCrewReplacements)");
                case LoadKind.PlainRewind:
                    return Today(LoadReconcileAction.Memory, CrewSkippedOnRewind);
                case LoadKind.ReFlyStart:
                    return Today(LoadReconcileAction.Bundle, BundleRestores);
            }
            throw UnknownKind(kind);
        }

        private static LoadReconcileDecision DecideKerbalSlots(LoadKind kind)
        {
            switch (kind)
            {
                case LoadKind.Cold:
                case LoadKind.StockRevert:
                case LoadKind.QuickloadFlight:
                case LoadKind.InSessionOther:
                    return Today(LoadReconcileAction.Save,
                        CrewAndSlotsFromNode + " (LedgerOrchestrator.Kerbals.LoadSlots)");
                case LoadKind.ReFlyStart:
                case LoadKind.DiscardReFly:
                    return Today(LoadReconcileAction.Memory,
                        "ParsekScenario.OnLoad puts the slots back over the loaded node's (KerbalsModule.CaptureSlots / RestoreSlots): "
                        + "the rewind point's save is older than the stand-ins given since");
                case LoadKind.PlainRewind:
                    return Today(LoadReconcileAction.Memory, CrewSkippedOnRewind);
            }
            throw UnknownKind(kind);
        }

        private static LoadReconcileDecision DecideGroupHierarchy(LoadKind kind)
        {
            switch (kind)
            {
                case LoadKind.Cold:
                    return Today(LoadReconcileAction.Save,
                        "ParsekScenario.LoadCrewAndGroupState (ShouldLoadGroupHierarchyFromSave: cold, not rewinding)");
                case LoadKind.PlainRewind:
                    return Today(LoadReconcileAction.Memory, CrewSkippedOnRewind);
                case LoadKind.ReFlyStart:
                    return Today(LoadReconcileAction.Bundle, BundleRestores);
                case LoadKind.DiscardReFly:
                case LoadKind.StockRevert:
                case LoadKind.QuickloadFlight:
                case LoadKind.InSessionOther:
                    return Today(LoadReconcileAction.Memory,
                        "ParsekScenario.ShouldLoadGroupHierarchyFromSave is false in session");
            }
            throw UnknownKind(kind);
        }

        private const string MissionsColdOnly =
            "MissionStore is loaded on the cold path only (the Re-Fly bundle does not carry it); a loop " +
            "ticked after the loaded clock starts over at it (MissionStore.RestampLoopsAheadOfClock)";

        private static LoadReconcileDecision DecideMissions(LoadKind kind)
        {
            switch (kind)
            {
                case LoadKind.Cold:
                    return Today(LoadReconcileAction.Save, "MissionStore.Load on the cold path");
                case LoadKind.PlainRewind:
                case LoadKind.ReFlyStart:
                case LoadKind.DiscardReFly:
                case LoadKind.StockRevert:
                    return Today(LoadReconcileAction.Memory, MissionsColdOnly);
                case LoadKind.QuickloadFlight:
                    return QuickloadOnly(LoadReconcileAction.Memory, MissionsColdOnly);
                case LoadKind.InSessionOther:
                    return InSessionOtherOnly(LoadReconcileAction.Memory, MissionsColdOnly);
            }
            throw UnknownKind(kind);
        }

        private const string MilestonesSceneChange =
            "list kept in memory; scene-change branch -> MilestoneStore.RestoreMutableState(node)";

        private static LoadReconcileDecision DecideMilestones(LoadKind kind)
        {
            switch (kind)
            {
                case LoadKind.Cold:
                    return Today(LoadReconcileAction.Save,
                        ColdSessionReset + "MilestoneStore.LoadMilestonesFromSaveNode reads GAME_STATE/PARSEK_MILESTONES ("
                        + ColdGameStateReader + "; " + ColdFilesFallback + ") + RestoreMutableState(node)");
                case LoadKind.PlainRewind:
                    return Today(LoadReconcileAction.Save,
                        "list kept in memory; ParsekScenario.HandleRewindOnLoad -> MilestoneStore.RestoreMutableState(node, resetUnmatched: true)");
                case LoadKind.ReFlyStart:
                    return Today(LoadReconcileAction.Bundle, BundleRestores);
                case LoadKind.StockRevert:
                    return Today(LoadReconcileAction.Save,
                        "list kept in memory; revert branch -> MilestoneStore.RestoreMutableState(node, resetUnmatched: true)");
                case LoadKind.DiscardReFly:
                    return Today(LoadReconcileAction.Save, MilestonesSceneChange);
                case LoadKind.QuickloadFlight:
                    return QuickloadOnly(LoadReconcileAction.Save, MilestonesSceneChange);
                case LoadKind.InSessionOther:
                    return InSessionOtherOnly(LoadReconcileAction.Save, MilestonesSceneChange);
            }
            throw UnknownKind(kind);
        }

        private const string VesselNamesMemory =
            "VesselNameStore is static memory loaded on the cold path only; a decision names the "
            + "vessel across rewinds and reloads, and the OnLoad tail re-applies it (recordings and the "
            + "save's proto vessels), the post-load pass the live vessels";
        private const string VesselNamesUndo =
            "ParsekScenario.OnLoad, after ClassifyRefined -> VesselNameStore.UndoCurrentFlightEpoch drops "
            + "the StockDialog / StockPartNaming decisions of the current flight epoch newest first, "
            + "restoring the decisions they replaced; ParsekRename decisions and a later one replacing "
            + "a stock decision stay (ruling 5); then as Memory: ";

        // Vessel names design 7.6 (ruling 5): a stock revert and Discard Re-fly cancel a flight
        // epoch and undo its stock renames. A Re-Fly Retry classifies as ReFlyStart, which a fresh
        // Re-Fly invoke shares (and that one cancels nothing), so the Retry undo runs in
        // RevertInterceptor.RetryHandler before its load, not here.
        private static LoadReconcileDecision DecideVesselNames(LoadKind kind)
        {
            switch (kind)
            {
                case LoadKind.Cold:
                    return Today(LoadReconcileAction.Save,
                        "VesselNameStore.Load on the cold path (ParsekScenario.OnLoad, before the committed trees load); "
                        + "a save-file load (F9, the Load menu) is Cold, so its names are the save's (design 7.6 ruling 5 "
                        + "no longer applies to it)");
                case LoadKind.StockRevert:
                    return Today(LoadReconcileAction.MemoryUndoRevertedFlight,
                        VesselNamesUndo + VesselNamesMemory);
                case LoadKind.DiscardReFly:
                    return Today(LoadReconcileAction.MemoryUndoRevertedFlight,
                        VesselNamesUndo + "the epoch is the discarded Re-Fly attempt's "
                        + "(RewindInvoker.RunStripActivateMarker started it); " + VesselNamesMemory);
                case LoadKind.ReFlyStart:
                    return Today(LoadReconcileAction.Memory,
                        VesselNamesMemory + "; a Retry (it classifies ReFlyStart too) has already undone the "
                        + "cancelled attempt's stock decisions in RevertInterceptor.RetryHandler, before its load; "
                        + "a fresh Re-Fly invoke undoes nothing");
                case LoadKind.PlainRewind:
                    return Today(LoadReconcileAction.Memory, VesselNamesMemory);
                case LoadKind.QuickloadFlight:
                    return QuickloadOnly(LoadReconcileAction.Memory, VesselNamesMemory);
                case LoadKind.InSessionOther:
                    return InSessionOtherOnly(LoadReconcileAction.Memory, VesselNamesMemory);
            }
            throw UnknownKind(kind);
        }
    
        private const string StockPoolReferenceFromSave =
            "ParsekScenario.LoadStockPoolReference -> StockPoolReference.LoadFrom installs the loaded node's "
            + "STOCK_POOL_REFERENCE: lastWritten and the counted rows must describe the pool of the same .sfs "
            + "(a save made mid-flight holds awards whose rows do not exist yet, a quicksave from before a merge "
            + "does not count the merged rows); a node without it starts each pool afresh at its first patch "
            + "(the live pool with every row counted)";
        private const string StockPoolReferenceAuthoritative =
            "; the first patch after this load is authoritative (a time-travel signal), so it writes the target "
            + "(earlier kept leaks are StockPoolAdjustment rows of the walk) and re-baselines, carrying the stepped "
            + "part of counted rows the ledger no longer holds as one adjustment row";

        // Committed-value rule plan 2.4: the reference and the live pool always come from the
        // same .sfs, so every kind installs the save's copy. Rows the in-memory ledger keeps
        // past the loaded clock are committed future (never stepped), and rows the loaded
        // reference counted that the ledger no longer holds are stepped back at the first patch.
        private static LoadReconcileDecision DecideStockPoolReference(LoadKind kind)
        {
            switch (kind)
            {
                case LoadKind.Cold:
                    return Today(LoadReconcileAction.Save, StockPoolReferenceFromSave);
                case LoadKind.PlainRewind:
                case LoadKind.ReFlyStart:
                    return Today(LoadReconcileAction.Save,
                        StockPoolReferenceFromSave + StockPoolReferenceAuthoritative);
                case LoadKind.DiscardReFly:
                    return Today(LoadReconcileAction.Save,
                        StockPoolReferenceFromSave + "; RevertInterceptor.DiscardReFlyHandler carries persistent.sfs's "
                        + "own PARSEK node around the rewind point's game but keeps the rewind point's own "
                        + "STOCK_POOL_REFERENCE (SpliceLiveParsekScenarioNode), because the file holds the rewind "
                        + "point's pools and the session's copy describes the pools its Re-Fly start wrote after the "
                        + "full-ledger walk (REFLY-DISCARD-AFTER-REWIND-LOSES-COMMITTED-FUTURE); the load's first "
                        + "walk passes reFlyDiscard" + StockPoolReferenceAuthoritative);
                // Consumed in the prologue, before the revert detector: the three refined
                // in-session kinds share one cell (a stock revert's flight rows were never
                // committed, so the save's reference describes the reverted pool exactly).
                case LoadKind.StockRevert:
                case LoadKind.QuickloadFlight:
                case LoadKind.InSessionOther:
                    return Today(LoadReconcileAction.Save, StockPoolReferenceFromSave);
            }
            throw UnknownKind(kind);
        }

        private const string RewindVesselHoldsMemory =
            "RewindVesselHold is static memory: the vessels a plain rewind held back stay held across "
            + "scene changes and reverts, which reload a world that no longer holds them; except a rescue "
            + "pickup hold (evidence rescue), which is released in place when the clock reaches the pickup, so "
            + "the loaded node's rescue holds replace memory's (RewindVesselHold.MergeRescueHoldsFromSave): a "
            + "revert to a launch made before the release gets the hold back for a world that lacks the pod, "
            + "a save written after it brings none. A stock revert then ADDS the holds of what the committed "
            + "future uses in the reverted-to world (ParsekScenario.ApplyStockRevertVesselHolds, rewind design "
            + "1.8 rule 5), keeping memory's; a ship a ghost chain claims is left to the flight's chain feed, "
            + "which keeps a hold of it when it takes it out of the world "
            + "(ParsekFlightSpawnHost.KeepHoldOfChainShip)";

        // The landed world of these three loads can lack a ship an earlier rewind held (a launch or
        // a rewind point written while it was held), so no recompute finds it again.
        private const string RewindVesselHoldsRescueCarry =
            "Except the holds of ships the landed world lacks (RewindVesselHold.CarryHolds): the landed "
            + "save's own (the splice adds them, RewindVesselHold.AddLandedShipHolds, its copy replacing the "
            + "session's) and memory's taken at or before the landed clock, with a first claim after it, are "
            + "carried across the clear and then checked against the saved flights by the scan the landed "
            + "world goes through (ParsekScenario.RescanCarriedHolds: the plain rewind and the Discard Re-fly "
            + "in ApplyRewindVesselHolds, a Re-Fly start in RescanCarriedHoldsAtReFlyStart): one still used "
            + "stays held with that use's time, one nothing uses any more is put back as a real ship; "
            + "and except the rescue pickup holds (RewindVesselHold.CarryRescueHolds): memory's and the loaded "
            + "node's whose pickup is after the landed clock and whose pod the landed world lacks are carried "
            + "across the clear (and merged after the plain rewind's or Discard Re-fly's recompute, "
            + "MergeCarriedRescueHolds), because a world written while the pod was held cannot give it back; "
            + "the plain rewind's and Discard Re-fly's loaded node is the session's spliced around the landed "
            + "world, and the splice adds the landed file's own rescue holds (RewindVesselHold.AddLandedRescueHolds), "
            + "so a pod released after that file was written is still carried; "
            + "an over-kept hold is harmless, the release skips a pod the world already has";

        // Rewind design 10.13: the holds describe the world of the save that holds them (the
        // held vessels are absent from it), so a cold load takes the save's; a plain rewind
        // computes its own from the rewind save's world; a Re-Fly takes its own invoke holds;
        // a Discard Re-fly computes its own from the rewind point's world it lands in.
        private static LoadReconcileDecision DecideRewindVesselHolds(LoadKind kind)
        {
            switch (kind)
            {
                case LoadKind.Cold:
                    return Today(LoadReconcileAction.Save,
                        "ParsekScenario.LoadRewindVesselHolds -> RewindVesselHold.LoadFrom installs the loaded node's "
                        + "REWIND_VESSEL_HOLDS: the save's world lacks exactly those vessels");
                case LoadKind.PlainRewind:
                    return Today(LoadReconcileAction.Clear,
                        "cleared in the prologue; HandleRewindOnLoad -> ApplyRewindVesselHolds then holds what the "
                        + "committed future uses in the rewind save's world. " + RewindVesselHoldsRescueCarry);
                case LoadKind.ReFlyStart:
                    return Today(LoadReconcileAction.Clear,
                        "the Re-Fly invoke holds the vessels its rewind point's world brings back "
                        + "(RewindInvoker.HoldResurrectedVesselsWithCommittedFuture, saved on its marker and, with "
                        + "each ship's copy, as holds here, which outlive the session: "
                        + "RewindVesselHold.KeepShipTakenFromTheWorld). "
                        + RewindVesselHoldsRescueCarry);
                case LoadKind.DiscardReFly:
                    return Today(LoadReconcileAction.Clear,
                        "cleared in the prologue; the in-session branch's ApplyDiscardReFlyVesselHolds then holds "
                        + "what the committed future uses in the rewind point's world the discard lands in. "
                        + RewindVesselHoldsRescueCarry);
                // Consumed in the prologue, before the revert detector: one cell for all three.
                case LoadKind.StockRevert:
                case LoadKind.QuickloadFlight:
                case LoadKind.InSessionOther:
                    return Today(LoadReconcileAction.Memory, RewindVesselHoldsMemory);
            }
            throw UnknownKind(kind);
        }

        private const string LedgerHeldWindowFromSave =
            "ParsekScenario.LoadLedgerHeldWindow -> LedgerHeldWindow.InstallAfterLoad installs the loaded node's "
            + "ledgerHeldThroughUT while the loaded save's clock is behind it (a save written inside a "
            + "Rewind-to-Launch lead window holds the rows up to it), none otherwise: the held-through UT "
            + "describes the world of the .sfs that carries it";

        // Todo REWIND-LEAD-WINDOW-KSC-ACTIONS-LAND-IN-THE-FUTURE: the held-through UT says which
        // ledger rows a world already holds, so every load takes the loaded save's copy, except a
        // plain rewind, whose OnLoad node is persistent.sfs carrying the session's node: it sets
        // its own from the rewind save.
        private static LoadReconcileDecision DecideLedgerHeldWindow(LoadKind kind)
        {
            switch (kind)
            {
                case LoadKind.Cold:
                case LoadKind.ReFlyStart:
                    return Today(LoadReconcileAction.Save, LedgerHeldWindowFromSave);
                case LoadKind.PlainRewind:
                    return Today(LoadReconcileAction.Clear,
                        "cleared in the prologue; HandleRewindOnLoad -> LedgerHeldWindow.SetAtRewind then sets the "
                        + "rewind save's own UT (before the lead-time windback, raised to the held-through UT that save "
                        + "carries, read in RecordingStore.ExecuteRewindSaveLoad) when it lies ahead of the wound-back clock");
                case LoadKind.DiscardReFly:
                    return Today(LoadReconcileAction.Save,
                        LedgerHeldWindowFromSave + "; RevertInterceptor.SpliceLiveParsekScenarioNode keeps the rewind "
                        + "point's own value around the session's carried node, as it keeps its STOCK_POOL_REFERENCE");
                // Consumed in the prologue, before the revert detector: one cell for all three.
                case LoadKind.StockRevert:
                case LoadKind.QuickloadFlight:
                case LoadKind.InSessionOther:
                    return Today(LoadReconcileAction.Save, LedgerHeldWindowFromSave);
            }
            throw UnknownKind(kind);
        }
        private const string PlaybackReplayScopeMemory =
            "PlaybackScopeTracker is static memory, kept across the load (the latch only grows in a "
            + "session); the loaded node's PLAYBACK_REPLAY_SCOPE is an earlier copy of the same memory";

        // archived todo REPLAY-SCOPE-LOST-ON-SAVE-LOAD (owner ruling 2026-11-01: every current ghost is
        // drawn and relays after any load). A cold load takes the save's latch, after the reset
        // cleared memory's; a plain rewind and a Re-Fly start keep memory's and add the copy of
        // the save they land in (a recording replaying when that save was written replays again
        // from its UT); every other load keeps memory's. A plain rewind, a Re-Fly start and a
        // Discard Re-fly also latch the committed history the save they land in does not hold
        // (the restored-world reconcile, todo REWIND-LOSES-HISTORY-FLOWN-AFTER-SAVE).
        private static LoadReconcileDecision DecidePlaybackReplayScope(LoadKind kind)
        {
            switch (kind)
            {
                case LoadKind.Cold:
                    return Today(LoadReconcileAction.Save,
                        "ParsekScenario.LoadPlaybackReplayScope -> PlaybackScopeTracker.InstallFromSave installs the "
                        + "loaded node's PLAYBACK_REPLAY_SCOPE after ResetSaveScopedSessionState cleared memory's");
                case LoadKind.PlainRewind:
                    return Today(LoadReconcileAction.Memory,
                        PlaybackReplayScopeMemory + "; RecordingStore.ExecuteRewindSaveLoad adds the rewind save's own "
                        + "copy (PlaybackScopeTracker.UnionFromScenarios over the parsed save; the OnLoad node is "
                        + "persistent.sfs carrying the session's node), and ParsekScenario.LatchRewindMaterializedHistory "
                        + "latches the committed history that save does not hold (the restored-world reconcile, "
                        + "PlaybackScopeTracker.LatchForRewindMaterialize) and notes those "
                        + "of which only the flags are missing (PlaybackScopeTracker.OweFlags)");
                case LoadKind.ReFlyStart:
                    return Today(LoadReconcileAction.Memory,
                        "PlaybackScopeTracker is static memory, kept across the load; "
                        + "ParsekScenario.LoadPlaybackReplayScope adds the RP quicksave's own copy (the OnLoad node, "
                        + "PlaybackScopeTracker.UnionFromSave); after the strip the restored-world reconcile "
                        + "(ParsekScenario.ReconcileRestoredWorldAtReFlyStart) latches the committed history the RP "
                        + "quicksave does not hold (PlaybackScopeTracker.LatchForRewindMaterialize)");
                case LoadKind.DiscardReFly:
                    return Today(LoadReconcileAction.Memory,
                        PlaybackReplayScopeMemory + " (RevertInterceptor.SpliceLiveParsekScenarioNode carries the "
                        + "session's node; the Re-Fly start already added the rewind point's copy); "
                        + "ParsekScenario.ApplyDiscardReFlyVesselHolds runs the restored-world reconcile "
                        + "(ReconcileRestoredWorldAfterDiscardReFly), which latches the committed history the rewind "
                        + "point does not hold (PlaybackScopeTracker.LatchForRewindMaterialize)");
                // Consumed in the prologue, before the revert detector: one cell for all three.
                case LoadKind.StockRevert:
                case LoadKind.QuickloadFlight:
                case LoadKind.InSessionOther:
                    return Today(LoadReconcileAction.Memory, PlaybackReplayScopeMemory);
            }
            throw UnknownKind(kind);
        }

        private const string RemovedReplayFlagsReconcile =
            "RemovedReplayFlags is static memory, kept across the load; ParsekScenario."
            + "ReconcileRemovedReplayFlagsAtLoad then drops every removal after the loaded world's UT (the "
            + "LiveOnlyIncome drop's UT), since that world is from before it and the flag stands there again "
            + "or replay plants it at its moment";

        // Todo LOOP-REPLAY-REPLANTS-REMOVED-FLAG: a removed flag is world state, so a cold load
        // takes the save's copy; every other load keeps memory's and forgets the removals the
        // loaded world has not seen yet (a plain rewind's OnLoad node is persistent.sfs carrying
        // the session's node, so its own copy is no better than memory's).
        private static LoadReconcileDecision DecideRemovedReplayFlags(LoadKind kind)
        {
            switch (kind)
            {
                case LoadKind.Cold:
                    return Today(LoadReconcileAction.Save,
                        "ParsekScenario.LoadRemovedReplayFlags -> RemovedReplayFlags.LoadFrom installs the loaded node's "
                        + "REMOVED_REPLAY_FLAGS: the flags missing from the save's world because the player removed them");
                case LoadKind.PlainRewind:
                    return Today(LoadReconcileAction.ReconcileAtCutoff,
                        RemovedReplayFlagsReconcile + " (the rewind save's world UT, HandleRewindOnLoad's timeline break)");
                case LoadKind.ReFlyStart:
                case LoadKind.DiscardReFly:
                    return Today(LoadReconcileAction.ReconcileAtCutoff, RemovedReplayFlagsReconcile);
                // Consumed in the prologue, before the revert detector: one cell for all three.
                case LoadKind.StockRevert:
                case LoadKind.QuickloadFlight:
                case LoadKind.InSessionOther:
                    return Today(LoadReconcileAction.ReconcileAtCutoff, RemovedReplayFlagsReconcile);
            }
            throw UnknownKind(kind);
        }

        private static LoadReconcileDecision DecideShipyardBuilds(LoadKind kind)
        {
            switch (kind)
            {
                case LoadKind.Cold:
                    return Today(LoadReconcileAction.Save,
                        "ParsekScenario.LoadShipyardBuilds -> ShipyardBuilds.LoadFrom installs the loaded node's "
                        + "SHIPYARD_BUILDS: every save that holds a built ship was written after the build was noted "
                        + "(KonstructionShipyardPatch.NoteBeforeStockSaves)");
                case LoadKind.PlainRewind:
                case LoadKind.ReFlyStart:
                case LoadKind.DiscardReFly:
                case LoadKind.StockRevert:
                case LoadKind.QuickloadFlight:
                case LoadKind.InSessionOther:
                    return Today(LoadReconcileAction.Memory,
                        "ShipyardBuilds is static memory, kept across the load: a row whose ship the loaded "
                        + "world does not hold matches nothing (the launch guid is new with every build)");
            }
            throw UnknownKind(kind);
        }

        private const string AwayDrivesReconcile =
            "AwayDriveLog is static memory, kept across the load; ParsekScenario.ReconcileAwayDrivesAtLoad then "
            + "drops every point after the loaded world's UT: that world's ships stand where they were then and "
            + "drive the stretch again";

        // World state like the removed flags, and with the same rule: the save's copy on a cold
        // load, memory's up to the loaded world's UT on every other.
        private static LoadReconcileDecision DecideAwayDrives(LoadKind kind)
        {
            switch (kind)
            {
                case LoadKind.Cold:
                    return Today(LoadReconcileAction.Save,
                        "ParsekScenario.LoadAwayDrives -> AwayDriveLog.LoadFrom installs the loaded node's AWAY_DRIVES: "
                        + "what the ships of the save's world drove since their last recording");
                case LoadKind.PlainRewind:
                case LoadKind.ReFlyStart:
                case LoadKind.DiscardReFly:
                    return Today(LoadReconcileAction.ReconcileAtCutoff, AwayDrivesReconcile);
                // Consumed in the prologue, before the revert detector: one cell for all three.
                case LoadKind.StockRevert:
                case LoadKind.QuickloadFlight:
                case LoadKind.InSessionOther:
                    return Today(LoadReconcileAction.ReconcileAtCutoff, AwayDrivesReconcile);
            }
            throw UnknownKind(kind);
        }

        private const string UnrecordedDeparturesMemory =
            "UnrecordedDepartures is static memory, kept across the load: a departure after the restored "
            + "world's landing is exactly what the restored-world reconcile reads to hold the vessel until "
            + "then (ParsekScenario.ApplyUnrecordedWorldVessels), so it is never dropped at the cutoff";

        // Todo REWIND-RESTORED-WORLD-PHASE-3 part B: a departure is world history the ledger
        // already paid (a recovery), so it follows the ledger's untagged rows: a cold load takes
        // the save's copy, the time-travel loads keep memory's, and a stock revert, which prunes
        // the reverted flight's untagged rows, drops the departures after the loaded world's UT.
        private const string UnrecordedDeparturesKept =
            "UnrecordedDepartures is static memory, kept across the load like the untagged ledger rows "
            + "(Keep); nothing reconciles the loaded world against it on this load";

        private static LoadReconcileDecision DecideUnrecordedDepartures(LoadKind kind)
        {
            switch (kind)
            {
                case LoadKind.Cold:
                    return Today(LoadReconcileAction.Save,
                        "ParsekScenario.LoadUnrecordedDepartures -> UnrecordedDepartures.LoadFrom installs the loaded "
                        + "node's UNRECORDED_DEPARTURES in the Cold flow: the departures the save's world has seen");
                case LoadKind.PlainRewind:
                case LoadKind.ReFlyStart:
                case LoadKind.DiscardReFly:
                    return Today(LoadReconcileAction.Memory, UnrecordedDeparturesMemory);
                case LoadKind.StockRevert:
                    return Today(LoadReconcileAction.MemoryUndoRevertedFlight,
                        "ParsekScenario.ReconcileUnrecordedDeparturesAtLoad puts the departures back to the set the "
                        + "revert target held at its flight entry (UnrecordedDepartures.RememberFlightEntry, taken with "
                        + "the ledger's flight entry rows): the reverted flight's departures go, as its untagged ledger "
                        + "rows do, and an older one stays whatever its UT, as the ledger keeps the rows its target "
                        + "held (owner ruling O2)");
                case LoadKind.QuickloadFlight:
                    return QuickloadOnly(LoadReconcileAction.Memory, UnrecordedDeparturesKept);
                case LoadKind.InSessionOther:
                    return InSessionOtherOnly(LoadReconcileAction.Memory, UnrecordedDeparturesKept);
            }
            throw UnknownKind(kind);
        }

        private const string RestoredWorldCarryUpdated =
            "RestoredWorldCarry is static memory, kept across the load and updated at this load's unrecorded "
            + "pass (ParsekScenario.ApplyRestoredWorldCarry): the fresh pre-rewind capture wins, an older entry "
            + "a committed hire or station still needs stays, the rest is dropped";

        private const string RestoredWorldCarryKept =
            "RestoredWorldCarry is static memory, kept across the load (Keep): it only answers the hire pass "
            + "and the station restore of the world the last restored-world load made";

        private static LoadReconcileDecision DecideRestoredWorldCarry(LoadKind kind)
        {
            switch (kind)
            {
                case LoadKind.Cold:
                    return Today(LoadReconcileAction.Save,
                        "ParsekScenario.LoadRestoredWorldCarry -> RestoredWorldCarry.LoadFrom installs the loaded "
                        + "node's RESTORED_WORLD_CARRY in the Cold flow: what the save's restored world still needs");
                case LoadKind.PlainRewind:
                case LoadKind.ReFlyStart:
                case LoadKind.DiscardReFly:
                    return Today(LoadReconcileAction.Memory, RestoredWorldCarryUpdated);
                case LoadKind.StockRevert:
                    return Today(LoadReconcileAction.Memory, RestoredWorldCarryKept);
                case LoadKind.QuickloadFlight:
                    return QuickloadOnly(LoadReconcileAction.Memory, RestoredWorldCarryKept);
                case LoadKind.InSessionOther:
                    return InSessionOtherOnly(LoadReconcileAction.Memory, RestoredWorldCarryKept);
            }
            throw UnknownKind(kind);
        }

        private const string UninstallGapNotRead =
            "the savedAtUT stamp is not read: in memory Parsek was installed the whole time, so no uninstall gap "
            + "can lie behind this load (UninstallGapDetector runs in the Cold flow only)";

        private static LoadReconcileDecision DecideUninstallGapDetection(LoadKind kind)
        {
            switch (kind)
            {
                case LoadKind.Cold:
                    return Today(LoadReconcileAction.Save,
                        "ParsekScenario.OnLoadPhaseUninstallGapDetect reads the loaded node's savedAtUT against the "
                        + "save's FLIGHTSTATE clock (UninstallGapDetector.Decide) and arms a GAP_TAKEOVER when the "
                        + "save was played on without Parsek");
                case LoadKind.PlainRewind:
                case LoadKind.ReFlyStart:
                case LoadKind.DiscardReFly:
                case LoadKind.StockRevert:
                    return Today(LoadReconcileAction.Keep, UninstallGapNotRead);
                case LoadKind.QuickloadFlight:
                    return QuickloadOnly(LoadReconcileAction.Keep, UninstallGapNotRead);
                case LoadKind.InSessionOther:
                    return InSessionOtherOnly(LoadReconcileAction.Keep, UninstallGapNotRead);
            }
            throw UnknownKind(kind);
        }

        private const string DockMarksUndone =
            "the committed rows stay in memory with their marks; ParsekScenario.ClearDockMarksUndoneByLoad drops "
            + "one whose docking recording is no longer committed when the loaded save's own row carries no mark";

        // Todo DOCK-MARK-SURVIVES-UNDONE-DOCK.
        private static LoadReconcileDecision DecideDockSupersedeMarks(LoadKind kind)
        {
            switch (kind)
            {
                case LoadKind.Cold:
                    return Today(LoadReconcileAction.Save,
                        "RecordingTreeRecordCodec reads terminalSpawnSupersededBy with the row it rebuilds");
                case LoadKind.PlainRewind:
                    return Today(LoadReconcileAction.ReconcileAtCutoff,
                        "ParsekScenario.ClearDockMarksUndoneByRewind drops a mark whose docking recording is gone when "
                        + "the rewind lands before the end of the marked ship's recorded flight "
                        + "(RewindSpawnScope.RewindLandsBeforeDocking)");
                case LoadKind.ReFlyStart:
                    return Today(LoadReconcileAction.MemoryUndoRevertedFlight,
                        DockMarksUndone + "; run by RewindInvoker.ConsumePostLoad right after the bundle restore "
                        + "(ClearDockMarksUndoneByReFlyStart), because the active-tree restore can hold a committed "
                        + "docking mission detached until then");
                case LoadKind.DiscardReFly:
                    return Today(LoadReconcileAction.MemoryUndoRevertedFlight,
                        DockMarksUndone + " (the rewind point's save, parked by DiscardReFlyHandler)");
                case LoadKind.StockRevert:
                    return Today(LoadReconcileAction.MemoryUndoRevertedFlight, DockMarksUndone);
                case LoadKind.QuickloadFlight:
                    return QuickloadOnly(LoadReconcileAction.MemoryUndoRevertedFlight, DockMarksUndone);
                case LoadKind.InSessionOther:
                    return InSessionOtherOnly(LoadReconcileAction.Memory,
                        "the committed rows stay in memory with their marks: a scene change undoes no docking");
            }
            throw UnknownKind(kind);
        }

        private const string VesselEndsUndone =
            "ParsekScenario.OnLoad in-session branch -> ReconcileVesselEndsAtLoad drops the "
            + "rows the loaded state did not hold (ResolveRowsHeldByLoadedState; the UT decides when that is "
            + "unknown): the vessel stands again";
        private const string VesselEndsKept =
            "the timeline is append-only on Parsek's own time travel, so the row stays, as a recovery row does "
            + "(design-competitive-multiplayer.md 6.2)";

        private static LoadReconcileDecision DecideVesselEndedRows(LoadKind kind)
        {
            switch (kind)
            {
                case LoadKind.Cold:
                    return Today(LoadReconcileAction.Save,
                        "the cold branch reads the save's own GAME_STATE/LEDGER (LedgerOrchestrator.OnKspLoad): a "
                        + "loss after that save is not in it");
                case LoadKind.PlainRewind:
                    return Today(LoadReconcileAction.Keep, VesselEndsKept);
                case LoadKind.ReFlyStart:
                    return Today(LoadReconcileAction.Keep, VesselEndsKept
                        + "; RewindInvoker.ConsumePostLoad's bundle restore puts the same ledger back");
                case LoadKind.DiscardReFly:
                    return Today(LoadReconcileAction.Keep, VesselEndsKept
                        + "; a Re-Fly session writes none of its own (VesselEndCaptureDecision.ReFlySession)");
                case LoadKind.StockRevert:
                    return Today(LoadReconcileAction.Prune, VesselEndsUndone);
                case LoadKind.QuickloadFlight:
                    return QuickloadOnly(LoadReconcileAction.Prune, VesselEndsUndone);
                case LoadKind.InSessionOther:
                    return InSessionOtherOnly(LoadReconcileAction.Keep,
                        "the ledger stays in memory: a scene change undoes no loss");
            }
            throw UnknownKind(kind);
        }

        private const string RescueAcceptDeferralsFromSave =
            "ParsekScenario.LoadRescueAcceptDeferrals -> RescueAcceptDeferrals.LoadFrom installs the loaded node's "
            + "RESCUE_ACCEPT_DEFERRALS: the rescues Active in the save's world whose stranded vessel that world lacks";

        private const string RescueAcceptDeferralsSpliceKeepsLanded =
            "; the OnLoad node is persistent.sfs carrying the session's node around the landed world, but "
            + "RevertInterceptor.SpliceLiveParsekScenarioNode keeps the landed file's own RESCUE_ACCEPT_DEFERRALS "
            + "(none when it had none), so the loaded copy is the landed world's; the drain re-plans each id against "
            + "that world (target present or half present, committed resolution, reserved kerbal, ledger accepted by "
            + "the landed clock) and an id the landed Space Center's patch rebuilds leaves the list there, so nothing "
            + "is regenerated twice";

        // Todo CONTRACT-REBUILD-SKIPS-ACCEPT-WORLD-EFFECTS (owner ruling 2026-11-20): the list
        // describes the world of the .sfs that carries it, so every load takes the loaded copy (a
        // scene change reads the copy OnSave just wrote). A plain rewind's and a Discard Re-fly's
        // OnLoad node is the session's node spliced around the landed world, and the splice keeps
        // the landed file's own list (todo RESCUE-DEFERRAL-LOST-ON-REWIND-LOAD), so a rescue the
        // rewind save or the rewind point already held Active with its vessel missing is
        // regenerated at the landed Space Center. A failed splice or write lands on the session's
        // last persistent.sfs, whose own node (written with that world) carries its own list.
        private static LoadReconcileDecision DecideRescueAcceptDeferrals(LoadKind kind)
        {
            switch (kind)
            {
                case LoadKind.Cold:
                case LoadKind.ReFlyStart:
                    return Today(LoadReconcileAction.Save, RescueAcceptDeferralsFromSave);
                case LoadKind.PlainRewind:
                    return Today(LoadReconcileAction.Save,
                        RescueAcceptDeferralsFromSave + RescueAcceptDeferralsSpliceKeepsLanded
                        + " (the rewind save's, through RewindLauncher.WriteRewindGameAsPersistent)");
                case LoadKind.DiscardReFly:
                    return Today(LoadReconcileAction.Save,
                        RescueAcceptDeferralsFromSave + RescueAcceptDeferralsSpliceKeepsLanded
                        + " (the rewind point's, through RevertInterceptor.WriteRewindPointGameAsPersistent)");
                // Consumed in the prologue, before the revert detector: one cell for all three.
                case LoadKind.StockRevert:
                case LoadKind.QuickloadFlight:
                case LoadKind.InSessionOther:
                    return Today(LoadReconcileAction.Save, RescueAcceptDeferralsFromSave);
            }
            throw UnknownKind(kind);
        }

        private const string DamagedShipsFromSave =
            "ParsekScenario.LoadDamagedShips -> DamagedShips.LoadFrom installs the loaded node's DAMAGED_SHIPS: "
            + "which parts of the same save's vessels are pieces of a damaged recorded ship";

        // The rows describe the loaded world's own vessels, so they come from the file the world
        // comes from, on every kind.
        private static LoadReconcileDecision DecideDamagedShips(LoadKind kind)
        {
            switch (kind)
            {
                case LoadKind.Cold:
                case LoadKind.ReFlyStart:
                case LoadKind.StockRevert:
                case LoadKind.QuickloadFlight:
                case LoadKind.InSessionOther:
                    return Today(LoadReconcileAction.Save, DamagedShipsFromSave);
                case LoadKind.PlainRewind:
                case LoadKind.DiscardReFly:
                    return Today(LoadReconcileAction.Save, DamagedShipsFromSave
                        + "; RevertInterceptor.SpliceLiveParsekScenarioNode keeps the landed file's rows");
            }
            throw UnknownKind(kind);
        }

        private const string LoopRunsFromSave =
            "ParsekScenario.LoadLoopRuns -> MissionLoopUnitBuilder.LoadRuns hands on the loaded node's LOOP_RUNS: "
            + "the ships on their way at the save's own UT, taken up by the first build of each mission, and by none "
            + "while the clock is further back than that";

        // They are ships of the time of the save, so they come from the file the clock comes from, on every kind.
        private static LoadReconcileDecision DecideLoopRuns(LoadKind kind)
        {
            switch (kind)
            {
                case LoadKind.Cold:
                case LoadKind.ReFlyStart:
                case LoadKind.StockRevert:
                case LoadKind.QuickloadFlight:
                case LoadKind.InSessionOther:
                    return Today(LoadReconcileAction.Save, LoopRunsFromSave);
                case LoadKind.PlainRewind:
                case LoadKind.DiscardReFly:
                    return Today(LoadReconcileAction.Save, LoopRunsFromSave
                        + "; the landed file's are of a later UT, so none is taken up");
            }
            throw UnknownKind(kind);
        }

        internal const string RaceLinkFromSave =
            "ParsekRaceScenario.OnLoad reads the mark from the loaded save's race scenario node "
            + "(RaceLinkCodec.TryRead): identity that never changes after creation; every load takes "
            + "the loaded save's copy (design 15.7), with the space center that local.cfg, which no load "
            + "takes back, says the player moved to (RaceSession.MarkNow)";

        internal const string RaceSharedMarkFromSave =
            "ParsekRaceScenario.OnLoad reads it from the loaded save's race scenario node "
            + "(RaceSharedMark.Load), and RaceSyncDriver.OnSessionStart keeps the higher one of it and what "
            + "this visit of the save has shared: what was shared stays shared, whatever is loaded";

        private static LoadReconcileDecision DecideRaceSharedMark(LoadKind kind)
        {
            switch (kind)
            {
                case LoadKind.Cold:
                case LoadKind.PlainRewind:
                case LoadKind.ReFlyStart:
                case LoadKind.DiscardReFly:
                case LoadKind.StockRevert:
                case LoadKind.QuickloadFlight:
                case LoadKind.InSessionOther:
                    return Today(LoadReconcileAction.Save, RaceSharedMarkFromSave);
            }
            throw UnknownKind(kind);
        }

        internal const string RaceFactsFromSave =
            "ParsekRaceScenario.OnLoad reads them from the loaded save's race scenario node (RaceFactsNode.Load), and "
            + "ParsekRaceBoot.TakeFactsOfSave adds them to FactCapture, ";

        private static LoadReconcileDecision DecideRaceFacts(LoadKind kind)
        {
            switch (kind)
            {
                case LoadKind.Cold:
                    return Today(LoadReconcileAction.Save, RaceFactsFromSave
                        + "which ParsekScenario.ResetSaveScopedSessionState has emptied: another save, another history (design 15.7)");
                case LoadKind.PlainRewind:
                case LoadKind.ReFlyStart:
                case LoadKind.DiscardReFly:
                case LoadKind.StockRevert:
                case LoadKind.QuickloadFlight:
                case LoadKind.InSessionOther:
                    return Today(LoadReconcileAction.Union, RaceFactsFromSave
                        + "which this load leaves as it is: what the player did goes on through it (design 15.7)");
            }
            throw UnknownKind(kind);
        }

        // Design 15.7: the mark holds only the race's identity and choices, fixed when the save
        // is created, so no load kind needs memory's copy, a carry or a reconcile. The race
        // scenario module's OnLoad sees no load kind at all: one cell for every kind. A load while
        // Parsek is inert (a backup hold, a load fault, a KRASH practice) takes the save's
        // copy too: held verbatim, and written back as loaded by OnSave.
        private static LoadReconcileDecision DecideRaceLink(LoadKind kind)
        {
            switch (kind)
            {
                case LoadKind.Cold:
                case LoadKind.PlainRewind:
                case LoadKind.ReFlyStart:
                case LoadKind.DiscardReFly:
                case LoadKind.StockRevert:
                case LoadKind.QuickloadFlight:
                case LoadKind.InSessionOther:
                    return Today(LoadReconcileAction.Save, RaceLinkFromSave);
            }
            throw UnknownKind(kind);
        }

        private const string AlarmShipsFromSave =
            "ParsekScenario.LoadAlarmShips -> AlarmShipLinks.LoadFrom installs the loaded node's ALARM_SHIPS: "
            + "the ships of the alarms in the same save's stock alarm list";

        private const string AlarmShipsMerged =
            "; AlarmCarry.ApplyTo merged the live alarms into the loaded game and wrote the ships of the merged "
            + "list into its PARSEK node";

        // Owner ruling 2026-12-29 ("Keep all my alarms"): the merge happens in the loaded game
        // before the load (AlarmCarry), so the list and the ships of its alarms always come from
        // one file and OnLoad takes the save's on every kind. F9, the Load menu and a stock revert
        // merge nothing.
        private static LoadReconcileDecision DecideAlarmShips(LoadKind kind)
        {
            switch (kind)
            {
                case LoadKind.Cold:
                    return Today(LoadReconcileAction.Save, AlarmShipsFromSave);
                case LoadKind.ReFlyStart:
                    return Today(LoadReconcileAction.Save, AlarmShipsFromSave + AlarmShipsMerged);
                case LoadKind.PlainRewind:
                case LoadKind.DiscardReFly:
                    return Today(LoadReconcileAction.Save, AlarmShipsFromSave + AlarmShipsMerged
                        + ", and RevertInterceptor.SpliceLiveParsekScenarioNode keeps that node's rows");
                // Consumed in the prologue, before the revert detector: one cell for all three.
                case LoadKind.StockRevert:
                case LoadKind.QuickloadFlight:
                case LoadKind.InSessionOther:
                    return Today(LoadReconcileAction.Save, AlarmShipsFromSave);
            }
            throw UnknownKind(kind);
        }
    }
}
