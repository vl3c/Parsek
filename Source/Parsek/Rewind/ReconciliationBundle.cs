using System;
using System.Collections.Generic;

namespace Parsek
{
    /// <summary>
    /// Phase 6 of Rewind-to-Staging (design §6.4 reconciliation table): captures
    /// the in-memory state that must survive a quicksave load, then re-applies
    /// it after KSP has overwritten the global state with the saved .sfs.
    ///
    /// <para>
    /// [ERS-exempt — Phase 6] <see cref="Capture"/> reads
    /// <see cref="RecordingStore.CommittedRecordings"/> directly; it captures a
    /// snapshot of the global list (not a supersede-aware ERS view) because the
    /// whole purpose of the bundle is to preserve the raw list across a load.
    /// The file is allowlisted in <c>scripts/ers-els-audit-allowlist.txt</c>.
    /// </para>
    /// </summary>
    internal struct ReconciliationBundle
    {
        /// <summary>
        /// Shallow snapshot of <see cref="RecordingStore.CommittedRecordings"/>
        /// at capture time. Preserves the list identity; the <see cref="Recording"/>
        /// objects are the same references (not deep clones) so subsequent
        /// mutations outside the bundle are visible post-restore.
        /// </summary>
        public List<Recording> Recordings;

        /// <summary>
        /// Shallow snapshot of <see cref="RecordingStore.CommittedTrees"/> at
        /// capture time. The parallel tree list must round-trip alongside
        /// <see cref="Recordings"/> because ghost playback, EffectiveState, and
        /// every tree-aware consumer reads it directly — without the snapshot,
        /// a restore-after-load would leave trees empty even though the
        /// recordings list was re-installed.
        /// </summary>
        public List<RecordingTree> Trees;

        /// <summary>
        /// Snapshot of <see cref="Ledger.Actions"/>. Preserves ordering.
        /// </summary>
        public List<GameAction> Actions;

        /// <summary>
        /// Snapshot of <see cref="Logistics.RouteEventLog.StoredRows"/>, in order. The route event
        /// log stays in memory across an in-session load like the route store, so the rewind
        /// seam restores it itself: <c>Restore(cutoff)</c> keeps the events at or before the
        /// cutoff (the Rec-1 retire), the rollback overload restores it whole.
        /// </summary>
        public List<Logistics.RouteEvent> RouteEvents;

        /// <summary>Snapshot of <see cref="ParsekScenario.RewindPoints"/>.</summary>
        public List<RewindPoint> RewindPoints;

        /// <summary>Snapshot of <see cref="ParsekScenario.RecordingSupersedes"/>.</summary>
        public List<RecordingSupersedeRelation> RecordingSupersedes;

        /// <summary>Snapshot of <see cref="ParsekScenario.RecordingRewindRetirements"/>.</summary>
        public List<RecordingRewindRetirement> RecordingRewindRetirements;

        /// <summary>Snapshot of <see cref="ParsekScenario.LedgerTombstones"/>.</summary>
        public List<LedgerTombstone> LedgerTombstones;

        /// <summary>Snapshot of the active session marker (may be null).</summary>
        public ReFlySessionMarker ActiveReFlySessionMarker;

        /// <summary>Snapshot of the active merge journal (may be null).</summary>
        public MergeJournal ActiveMergeJournal;

        /// <summary>Shallow copy of <c>CrewReservationManager.crewReplacements</c>.</summary>
        public Dictionary<string, string> CrewReplacements;

        /// <summary>Shallow copy of <c>GroupHierarchyStore.groupParents</c>.</summary>
        public Dictionary<string, string> GroupParents;

        /// <summary>Shallow copy of <c>GroupHierarchyStore.hiddenGroups</c>.</summary>
        public HashSet<string> HiddenGroups;

        /// <summary>Snapshot of <c>MilestoneStore.Milestones</c>.</summary>
        public List<Milestone> Milestones;

        /// <summary>
        /// Shallow snapshot of <c>RouteStore.CommittedRoutes</c> (dormant-routes
        /// extension). RouteStore is preserved in memory across every in-session
        /// load (LoadRoutesFrom is cold-start-only), so the rewind seam must
        /// move-and-replace the route lists itself: <c>Restore(cutoff)</c>
        /// classifies these via <c>RouteRewindClassifier.Classify</c> - routes
        /// created after the cutoff go dormant, kept routes get their
        /// forward-looking cycle state reconciled.
        /// </summary>
        public List<Logistics.Route> Routes;

        /// <summary>Shallow snapshot of <c>RouteStore.DormantRoutes</c> (still-future
        /// entries from earlier, deeper rewinds; carried forward by the classify).</summary>
        public List<Logistics.Route> DormantRoutes;

        /// <summary>
        /// Shallow snapshot of <c>GameStateRecorder.PendingScienceSubjects</c>
        /// (value-type entries, so the copies are independent). The pending
        /// science list is in-memory only (never serialized to .sfs) and the
        /// re-fly load deliberately skips the quickload discard
        /// (<c>ParsekScenario.ShouldRunQuickloadDiscard</c> returns false while
        /// the session/invoke is active), so without bundle coverage a subject
        /// captured after the rewind point would survive the revert and later be
        /// credited at the merge for an experiment that never happened on the
        /// surviving timeline. <c>Restore(cutoff)</c> classifies these by
        /// <c>captureUT</c>; the parameterless rollback overload restores them
        /// wholesale (blind).
        /// </summary>
        public List<PendingScienceSubject> PendingScienceSubjects;

        /// <summary>
        /// Captures a <see cref="ReconciliationBundle"/> from the current in-memory
        /// state. Creates shallow copies so later mutations do not leak into the
        /// bundle.
        /// </summary>
        public static ReconciliationBundle Capture()
        {
            var bundle = new ReconciliationBundle
            {
                Recordings = new List<Recording>(),
                Trees = new List<RecordingTree>(),
                Actions = new List<GameAction>(),
                RouteEvents = new List<Logistics.RouteEvent>(),
                RewindPoints = new List<RewindPoint>(),
                RecordingSupersedes = new List<RecordingSupersedeRelation>(),
                RecordingRewindRetirements = new List<RecordingRewindRetirement>(),
                LedgerTombstones = new List<LedgerTombstone>(),
                ActiveReFlySessionMarker = null,
                ActiveMergeJournal = null,
                CrewReplacements = new Dictionary<string, string>(),
                GroupParents = new Dictionary<string, string>(),
                HiddenGroups = new HashSet<string>(),
                Milestones = new List<Milestone>(),
                Routes = new List<Logistics.Route>(),
                DormantRoutes = new List<Logistics.Route>(),
                PendingScienceSubjects = new List<PendingScienceSubject>(),
            };

            // Pending science subjects: shallow snapshot (struct entries copy by value).
            var pendingScience = GameStateRecorder.PendingScienceSubjects;
            if (pendingScience != null)
            {
                for (int i = 0; i < pendingScience.Count; i++)
                    bundle.PendingScienceSubjects.Add(pendingScience[i]);
            }

            // Routes (dormant-routes extension): both lists, shallow.
            var committedRoutesSnapshot = Logistics.RouteStore.CommittedRoutes;
            if (committedRoutesSnapshot != null)
            {
                for (int i = 0; i < committedRoutesSnapshot.Count; i++)
                    bundle.Routes.Add(committedRoutesSnapshot[i]);
            }
            var dormantRoutesSnapshot = Logistics.RouteStore.DormantRoutes;
            if (dormantRoutesSnapshot != null)
            {
                for (int i = 0; i < dormantRoutesSnapshot.Count; i++)
                    bundle.DormantRoutes.Add(dormantRoutesSnapshot[i]);
            }

            // Recordings: shallow snapshot (references preserved).
            var committed = RecordingStore.CommittedRecordings;
            if (committed != null)
            {
                for (int i = 0; i < committed.Count; i++)
                    bundle.Recordings.Add(committed[i]);
            }

            // Trees: shallow snapshot parallel to Recordings.
            var committedTrees = RecordingStore.CommittedTrees;
            if (committedTrees != null)
            {
                for (int i = 0; i < committedTrees.Count; i++)
                    bundle.Trees.Add(committedTrees[i]);
            }

            // Ledger actions snapshot.
            var actions = Ledger.Actions;
            if (actions != null)
            {
                for (int i = 0; i < actions.Count; i++)
                    bundle.Actions.Add(actions[i]);
            }

            // Route event log snapshot, as it is stored (folded catch-up runs stay folded).
            var routeEvents = Logistics.RouteEventLog.StoredRows;
            for (int i = 0; i < routeEvents.Count; i++)
                bundle.RouteEvents.Add(routeEvents[i]);

            // Scenario lists.
            var scenario = ParsekScenario.Instance;
            if (!object.ReferenceEquals(null, scenario))
            {
                if (scenario.RewindPoints != null)
                    bundle.RewindPoints.AddRange(scenario.RewindPoints);
                if (scenario.RecordingSupersedes != null)
                    bundle.RecordingSupersedes.AddRange(scenario.RecordingSupersedes);
                if (scenario.RecordingRewindRetirements != null)
                    bundle.RecordingRewindRetirements.AddRange(scenario.RecordingRewindRetirements);
                if (scenario.LedgerTombstones != null)
                    bundle.LedgerTombstones.AddRange(scenario.LedgerTombstones);
                bundle.ActiveReFlySessionMarker = scenario.ActiveReFlySessionMarker;
                bundle.ActiveMergeJournal = scenario.ActiveMergeJournal;
            }

            // CrewReservationManager.
            bundle.CrewReplacements = CrewReservationManager.SnapshotReplacements();

            // GroupHierarchyStore: shallow copies of the parents dict + hidden
            // set. HideActive is a simple bool preserved implicitly via the
            // store (we do not alter it during an invocation).
            foreach (var kv in GroupHierarchyStore.GroupParents)
                bundle.GroupParents[kv.Key] = kv.Value;
            foreach (var h in GroupHierarchyStore.HiddenGroups)
                bundle.HiddenGroups.Add(h);

            // MilestoneStore.
            var milestones = MilestoneStore.Milestones;
            if (milestones != null)
                bundle.Milestones.AddRange(milestones);

            ParsekLog.Info("ReconciliationBundle",
                $"Captured: recs={bundle.Recordings.Count} trees={bundle.Trees.Count} " +
                $"actions={bundle.Actions.Count} routeEvents={bundle.RouteEvents.Count} " +
                $"rps={bundle.RewindPoints.Count} supersedes={bundle.RecordingSupersedes.Count} " +
                $"rewindRetirements={bundle.RecordingRewindRetirements.Count} " +
                $"tombstones={bundle.LedgerTombstones.Count} " +
                $"marker={(bundle.ActiveReFlySessionMarker != null)} " +
                $"journal={(bundle.ActiveMergeJournal != null)} " +
                $"crew={bundle.CrewReplacements.Count} groups={bundle.GroupParents.Count} " +
                $"hidden={bundle.HiddenGroups.Count} milestones={bundle.Milestones.Count} " +
                $"pendingScience={bundle.PendingScienceSubjects.Count}");

            return bundle;
        }

        /// <summary>
        /// Re-applies a captured bundle to the now-post-load global state. Replaces
        /// — not merges — each domain so restore-after-load does not produce
        /// duplicates. Idempotent: calling twice leaves the state identical to
        /// a single call.
        /// </summary>
        public static void Restore(ReconciliationBundle bundle)
            => Restore(bundle, double.PositiveInfinity);

        /// <summary>
        /// Restore overload carrying the Rec-1 route-event retire cutoff
        /// (<paramref name="dropRouteRowsAfterUT"/>; logistics &lt;-&gt; time-rewind
        /// determinism, plan <c>docs/dev/plans/fix-logistics-rewind-determinism.md</c>).
        /// The SUCCESS post-load path (<c>RewindInvoker.ConsumePostLoad</c>) passes the
        /// POST-LOAD live UT (= the loaded quicksave UT, the boundary the world reverted
        /// to) so abandoned-future route events are dropped to match the reverted world;
        /// the FAILED-load rollback (<c>TryRestoreBundle</c>) and every test / other caller
        /// use the parameterless overload above (<c>+inf</c> =&gt; retire nothing), so they
        /// stay route-blind.
        /// <para>
        /// The same cutoff also classifies the captured
        /// <see cref="PendingScienceSubjects"/>: entries with
        /// <c>captureUT &gt; cutoff</c> belong to the abandoned future and are
        /// dropped on the SUCCESS path; the parameterless (+inf) rollback
        /// restores the list wholesale. Strict <c>&gt;</c> mirrors the Rec-1
        /// contract (see <c>RouteEventRetire.ShouldRetireAtRewind</c>):
        /// an entry stamped exactly at the cutoff fired at-or-before the state
        /// the loaded quicksave embeds, so its effect is part of the reverted
        /// world and the entry must be kept. Do NOT "fix" this to <c>&gt;=</c>.
        /// </para>
        /// <para>
        /// This overload has no loaded-save route copy, so the kept routes' loop cursors stay
        /// at the reconcile's -1 reset; the Re-Fly start passes the RP quicksave's own routes
        /// through the overload below.
        /// </para>
        /// </summary>
        public static void Restore(ReconciliationBundle bundle, double dropRouteRowsAfterUT)
            => Restore(bundle, dropRouteRowsAfterUT, null, double.NaN);

        /// <summary>
        /// <see cref="Restore(ReconciliationBundle, double)"/> plus the loaded save's own
        /// committed route copy (<paramref name="loadedSaveRoutes"/>, the RP quicksave's ROUTES)
        /// and clock (<paramref name="loadedSaveUT"/>): after the shared route reconcile, each
        /// kept route takes its loop position back from that copy
        /// (<c>RouteLoadReconcile.RestoreLoopPositionAtRewindExit</c>), so the reconcile's
        /// cursor reset does not re-fire the crossing that most recently passed before the
        /// cutoff. Ignored on the route-blind (+inf) path.
        /// </summary>
        public static void Restore(
            ReconciliationBundle bundle, double dropRouteRowsAfterUT,
            IReadOnlyList<Logistics.Route> loadedSaveRoutes, double loadedSaveUT)
            => Restore(bundle, dropRouteRowsAfterUT, loadedSaveRoutes, loadedSaveUT, loadedSaveUT, null);

        /// <summary>
        /// <see cref="Restore(ReconciliationBundle, double, IReadOnlyList{Logistics.Route}, double)"/>
        /// plus the RP quicksave's own clock before its floor raise
        /// (<paramref name="loadedSaveClockUT"/>) and its route events
        /// (<paramref name="loadedSaveEvents"/>): a route with a kept row after that clock which
        /// the quicksave does not hold keeps its rebuilt cycle counters
        /// (<c>RouteLoadReconcile.SelectRoutesWithUnheldRowsAfterSaveClock</c>).
        /// </summary>
        public static void Restore(
            ReconciliationBundle bundle, double dropRouteRowsAfterUT,
            IReadOnlyList<Logistics.Route> loadedSaveRoutes, double loadedSaveUT,
            double loadedSaveClockUT, IReadOnlyList<Logistics.RouteEvent> loadedSaveEvents)
        {
            // RecordingStore: clear + re-add via the internal helpers. Trees
            // and recordings are parallel lists that MUST round-trip together
            // — clear both, install both — otherwise the ERS/ELS cache sees a
            // tree-less state and drops tree-scoped events on restore.
            RecordingStore.ClearCommittedInternal();
            RecordingStore.ClearCommittedTreesInternal();
            if (bundle.Recordings != null)
            {
                for (int i = 0; i < bundle.Recordings.Count; i++)
                    RecordingStore.AddCommittedInternal(bundle.Recordings[i]);
            }
            if (bundle.Trees != null)
            {
                for (int i = 0; i < bundle.Trees.Count; i++)
                    RecordingStore.AddCommittedTreeInternal(bundle.Trees[i]);
            }

            // Ledger actions: restored whole. The ledger holds no route rows (route events
            // live in RouteEventLog, todo LOGISTICS-WITHOUT-MONEY phase 2).
            Ledger.Clear();
            if (bundle.Actions != null && bundle.Actions.Count > 0)
                Ledger.RestoreActions(bundle.Actions);

            // Route events. Rec-1: DROP the events whose UT > the rewind cutoff so the
            // restored log matches the reverted world; the live re-fly then re-emits each
            // cycle, re-delivering cargo exactly once. The parameterless overload passes
            // +inf, so the failed-load rollback and test callers retire nothing.
            // The cutoff keys on the UT the loaded route copy describes when it lies after
            // the cutoff (an RP quicksave written inside a go-back rewind's lead-time window is
            // as of that rewind's save); everything else keeps the cutoff.
            double routeCutoffUT = Logistics.RouteLoadReconcile.ResolveLoadedRouteCutoffUT(
                dropRouteRowsAfterUT, loadedSaveRoutes, loadedSaveUT);
            // Kept (post-retire) events, reused below by the route seam's
            // status-derivation + counter-reconstruction pass over kept routes.
            List<Logistics.RouteEvent> keptStoredEvents = Logistics.RouteEventRetire.RetireFutureEvents(
                bundle.RouteEvents, routeCutoffUT, out int routeRowsRetired,
                out List<Logistics.RouteEvent> retiredRouteRows);
            Logistics.RouteEventLog.ReplaceAll(keptStoredEvents, "re-fly restore");
            IReadOnlyList<Logistics.RouteEvent> keptRouteEvents = Logistics.RouteEventRows.Of(keptStoredEvents);
            if (routeRowsRetired > 0)
                ParsekLog.Info("ReconciliationBundle",
                    "Restore: retired " + routeRowsRetired.ToString(System.Globalization.CultureInfo.InvariantCulture) +
                    " free-standing route row(s) with UT > cutoff " +
                    routeCutoffUT.ToString("R", System.Globalization.CultureInfo.InvariantCulture) + " (Rec-1)");
            // The committed trees were restored above, so the chain tips are the pre-rewind
            // ones whose snapshots carry these crossings. Called with no events too: the cutoff
            // still lowers every tip snapshot's watermark. The rollback (+inf) retires nothing.
            if (!double.IsPositiveInfinity(dropRouteRowsAfterUT))
            {
                ChainTipRouteCargo.CaptureRetiredRouteCargo(
                    retiredRouteRows, routeCutoffUT,
                    bundle.Routes, bundle.DormantRoutes, "re-fly restore");
            }

            // Routes (dormant-routes extension). RouteStore is preserved in
            // memory across in-session loads, so the rewind seam replaces both
            // route lists here: captured committed routes created AFTER the
            // cutoff move to dormant (invisible, non-firing, re-materialized by
            // RouteStore.MaterializeDueDormantRoutes when the re-flown timeline
            // reaches their CreatedUT); kept routes get their forward-looking
            // cycle state reconciled so the loop clock does not swallow re-flown
            // cycles against abandoned-future cursors. The parameterless
            // rollback overload (+inf) stays route-blind: no classification, no
            // reconcile, lists untouched - matching the Rec-1 contract.
            // The whole seam is the SHARED helper
            // RouteRewindClassifier.ReconcileStoreAtRewind so the go-back
            // rewind exit (ParsekScenario.HandleRewindOnLoad) runs the exact
            // same reconciliation and the two exits cannot drift.
            if (!double.IsPositiveInfinity(dropRouteRowsAfterUT))
            {
                Logistics.RouteRewindClassifier.ReconcileStoreAtRewind(
                    bundle.Routes,
                    bundle.DormantRoutes,
                    routeCutoffUT,
                    keptRouteEvents,
                    logTag: "ReconciliationBundle",
                    logPrefix: "Restore",
                    runningRoutesRunWhenBack: true);
                // The reconcile resets every kept loop cursor to -1, and the dispatch dedup keys
                // on a counter-based cycle id, so the first tick would re-fire the crossing that
                // most recently passed under a fresh id. Sets Route fields only (no ledger write).
                // A quicksave written inside a go-back's window is loaded with the cutoff at the
                // floor and no window retire, so a row kept after its own clock may be one it
                // does not hold: that route keeps the counters rebuilt from the kept rows.
                HashSet<string> keepRebuiltCounters =
                    Logistics.RouteLoadReconcile.SelectRoutesWithUnheldRowsAfterSaveClock(
                        keptRouteEvents, loadedSaveClockUT, routeCutoffUT, loadedSaveEvents);
                if (keepRebuiltCounters.Count > 0)
                    ParsekLog.Info("ReconciliationBundle",
                        "Restore: RP quicksave written inside a go-back window ownClockUT=" +
                        loadedSaveClockUT.ToString("R", System.Globalization.CultureInfo.InvariantCulture) +
                        " cutoff=" + routeCutoffUT.ToString("R", System.Globalization.CultureInfo.InvariantCulture) +
                        " savedEvents=" + (loadedSaveEvents == null
                            ? "unknown"
                            : loadedSaveEvents.Count.ToString(System.Globalization.CultureInfo.InvariantCulture)) +
                        ": " + keepRebuiltCounters.Count.ToString(System.Globalization.CultureInfo.InvariantCulture) +
                        " route(s) keep rebuilt cycle counters (rows kept after the save's own clock that it does not hold)");
                Logistics.RouteLoadReconcile.RestoreLoopPositionAtRewindExit(
                    loadedSaveRoutes,
                    routeCutoffUT,
                    loadedSaveUT,
                    logTag: "ReconciliationBundle",
                    logPrefix: "Restore",
                    keepRebuiltCountersRouteIds: keepRebuiltCounters,
                    newerPlayerStateRows: Logistics.RouteLoadReconcile.SelectPlayerStateRowsNewerThanTheSave(
                        keptRouteEvents, loadedSaveClockUT, routeCutoffUT, loadedSaveEvents));
            }

            // Pending science subjects: replace the live list's contents with the
            // captured snapshot. The list is in-memory only and the re-fly load
            // skips the quickload discard, so without this replace a subject
            // captured AFTER the rewind point would survive the revert still
            // tagged with its origin recording id and be credited at the merge
            // to a kept, non-superseded recording (science for an experiment
            // that never happened on the surviving timeline — tombstones cannot
            // reach a ScienceEarning row created after the merge). SUCCESS path
            // (finite cutoff): keep entries with captureUT <= cutoff, drop the
            // strictly-after ones (Rec-1 strict-> contract, see the overload
            // doc). Rollback (+inf): restore wholesale, blind — entries with a
            // NaN captureUT also restore on both paths because NaN > cutoff is
            // false (unclassifiable entries keep today's behavior).
            var livePendingScience = GameStateRecorder.PendingScienceSubjects;
            livePendingScience.Clear();
            int pendingScienceDropped = 0;
            if (bundle.PendingScienceSubjects != null)
            {
                for (int i = 0; i < bundle.PendingScienceSubjects.Count; i++)
                {
                    var subj = bundle.PendingScienceSubjects[i];
                    if (subj.captureUT > dropRouteRowsAfterUT)
                    {
                        pendingScienceDropped++;
                        continue;
                    }
                    livePendingScience.Add(subj);
                }
            }
            if (pendingScienceDropped > 0)
            {
                ParsekLog.Info("ReconciliationBundle",
                    "Restore: dropped " + pendingScienceDropped.ToString(System.Globalization.CultureInfo.InvariantCulture) +
                    " pending science subject(s) with captureUT > cutoff " +
                    dropRouteRowsAfterUT.ToString("R", System.Globalization.CultureInfo.InvariantCulture) +
                    $" (kept={livePendingScience.Count})");
            }

            // Scenario lists (may be null if the scenario hasn't loaded yet).
            var scenario = ParsekScenario.Instance;
            if (!object.ReferenceEquals(null, scenario))
            {
                scenario.RewindPoints = bundle.RewindPoints != null
                    ? new List<RewindPoint>(bundle.RewindPoints)
                    : new List<RewindPoint>();

                scenario.RecordingSupersedes = bundle.RecordingSupersedes != null
                    ? new List<RecordingSupersedeRelation>(bundle.RecordingSupersedes)
                    : new List<RecordingSupersedeRelation>();
                scenario.RecordingRewindRetirements = bundle.RecordingRewindRetirements != null
                    ? new List<RecordingRewindRetirement>(bundle.RecordingRewindRetirements)
                    : new List<RecordingRewindRetirement>();
                scenario.BumpSupersedeStateVersion();

                scenario.LedgerTombstones = bundle.LedgerTombstones != null
                    ? new List<LedgerTombstone>(bundle.LedgerTombstones)
                    : new List<LedgerTombstone>();
                scenario.BumpTombstoneStateVersion();

                scenario.ActiveReFlySessionMarker = bundle.ActiveReFlySessionMarker;
                scenario.ActiveMergeJournal = bundle.ActiveMergeJournal;
                // Re-fly Esc-menu button gate: this Restore can change the
                // marker in either direction (success path before
                // AtomicMarkerWrite — Apply re-fires there harmlessly;
                // rollback path on a failed LoadGame — only reachable here).
                ReFlyRevertButtonGate.Apply("ReconciliationBundle:Restore");
            }

            // CrewReservationManager.
            CrewReservationManager.RestoreReplacements(bundle.CrewReplacements);

            // GroupHierarchyStore: replace contents in place.
            GroupHierarchyStore.groupParents.Clear();
            if (bundle.GroupParents != null)
            {
                foreach (var kv in bundle.GroupParents)
                    GroupHierarchyStore.groupParents[kv.Key] = kv.Value;
            }
            GroupHierarchyStore.hiddenGroups.Clear();
            if (bundle.HiddenGroups != null)
            {
                foreach (var h in bundle.HiddenGroups)
                    GroupHierarchyStore.hiddenGroups.Add(h);
            }

            // MilestoneStore: clear + re-add.
            MilestoneStore.ClearAll();
            if (bundle.Milestones != null)
            {
                for (int i = 0; i < bundle.Milestones.Count; i++)
                {
                    MilestoneStore.RestoreMilestone(bundle.Milestones[i]);
                }
            }

            ParsekLog.Info("ReconciliationBundle",
                $"Restored: recs={(bundle.Recordings?.Count ?? 0)} trees={(bundle.Trees?.Count ?? 0)} " +
                $"actions={(bundle.Actions?.Count ?? 0)} " +
                $"routeEvents={Logistics.RouteEventLog.Events.Count} " +
                $"rps={(bundle.RewindPoints?.Count ?? 0)} supersedes={(bundle.RecordingSupersedes?.Count ?? 0)} " +
                $"rewindRetirements={(bundle.RecordingRewindRetirements?.Count ?? 0)} " +
                $"tombstones={(bundle.LedgerTombstones?.Count ?? 0)} " +
                $"marker={(bundle.ActiveReFlySessionMarker != null)} " +
                $"journal={(bundle.ActiveMergeJournal != null)} " +
                $"crew={(bundle.CrewReplacements?.Count ?? 0)} groups={(bundle.GroupParents?.Count ?? 0)} " +
                $"hidden={(bundle.HiddenGroups?.Count ?? 0)} milestones={(bundle.Milestones?.Count ?? 0)} " +
                $"pendingScience={livePendingScience.Count} pendingScienceDropped={pendingScienceDropped}");
        }
    }
}
