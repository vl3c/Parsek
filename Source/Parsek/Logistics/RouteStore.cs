using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek.Logistics
{
    /// <summary>
    /// Static in-memory store for committed supply routes (design §4.7).
    /// Survives scene changes within a KSP session. Save/load is handled by
    /// <see cref="ParsekScenario"/> driving <see cref="SaveRoutesTo"/> /
    /// <see cref="LoadRoutesFrom"/>.
    ///
    /// Phase 3 owns CRUD + codec drivers; Phase 5 adds
    /// <see cref="RevalidateSources(string)"/> which routes through
    /// <see cref="EffectiveState.ComputeERS"/>. This file must not read the
    /// raw committed-recording list or raw ledger actions directly; route
    /// everything through EffectiveState (CI gated by
    /// <c>scripts/grep-audit-ers-els.ps1</c>).
    /// </summary>
    internal static class RouteStore
    {
        private const string Tag = "Route";
        private const string RoutesParentNodeName = "ROUTES";
        private const string DormantRoutesParentNodeName = "DORMANT_ROUTES";
        private const string RouteChildNodeName = "ROUTE";
        private const string DismissedCandidatesNodeName = "DISMISSED_ROUTE_CANDIDATES";
        private const string DismissedTreeIdValueName = "treeId";
        internal const string PromptedCandidatesNodeName = "PROMPTED_ROUTE_CANDIDATES";
        private const string StateFloorValueName = "routeStateFloorUT";

        /// <summary>
        /// The <see cref="CopySavedRouteState"/> copy, also as Discard Re-fly writes it into the
        /// Parsek node of persistent.sfs: the file holds the rewind point's world around the
        /// abandoned session's routes, and a cold load of it (a crash before the next save, which
        /// drops the node) needs the rewind point's to reconcile them.
        /// </summary>
        internal const string SavedRouteStateNodeName = "SAVED_ROUTE_STATE";

        /// <summary>
        /// The UT the route state (this store's loop positions, and the route
        /// event log up to it) is settled through when that UT lies ahead of the clock; NaN
        /// otherwise. Only the go-back rewind creates one: its route reconcile keys on the rewind
        /// save's own UT, up to the lead-time windback after the clock, so the rows it keeps in
        /// that window lie in the clock's future without being an abandoned future. Every load
        /// that retires route rows after its UT reads the floor its save carries and retires
        /// only after the later of the two (<c>RouteLoadReconcile.ApplyRouteStateFloor</c>).
        /// Persisted as a sparse value beside ROUTES by <see cref="SaveRoutesTo"/>, so a save
        /// written inside the window carries it; set from the loaded save by every load
        /// (<see cref="LoadRoutesFrom"/> on the cold path, the in-session and rewind loads through
        /// <c>RouteLoadReconcile</c>), which drops it once the loaded clock has passed it.
        /// </summary>
        internal static double StateFloorUT { get; set; } = double.NaN;

        private static readonly List<Route> committedRoutes = new List<Route>();

        /// <summary>Read-only view of currently committed routes.</summary>
        internal static IReadOnlyList<Route> CommittedRoutes => committedRoutes;

        /// <summary>
        /// Dormant routes (rewind-visibility extension, plan
        /// <c>docs/dev/done/plans/plan-route-rewind-dormant-visibility.md</c>):
        /// routes whose <see cref="Route.CreatedUT"/> lies AFTER the last
        /// rewind cutoff. Invisible to every committed-route consumer (the
        /// orchestrator tick, RouteTreeGuard, the candidate finder, and the
        /// Logistics window all read <see cref="CommittedRoutes"/> only), so a
        /// dormant route cannot fire, bind its tree, or render. Populated by
        /// <c>RouteRewindClassifier.ReconcileStoreAtRewind</c> from BOTH rewind
        /// exits (<c>ReconciliationBundle.Restore(cutoff)</c> on Re-Fly and
        /// <c>ParsekScenario.HandleRewindOnLoad</c> on a go-back); drained by
        /// <see cref="MaterializeDueDormantRoutes"/> when the re-flown
        /// timeline passes each route's creation point. Persisted as the
        /// sparse DORMANT_ROUTES sibling of ROUTES.
        /// </summary>
        private static readonly List<Route> dormantRoutes = new List<Route>();

        /// <summary>Read-only view of dormant routes.</summary>
        internal static IReadOnlyList<Route> DormantRoutes => dormantRoutes;

        /// <summary>
        /// Every route a flight already has: the committed ones, and the dormant ones, which come back by
        /// themselves. A flight is offered as a candidate only when none of these repeats it: a second route
        /// made of it would take the dormant one's place for good (<see cref="MaterializeDueDormantRoutes"/>).
        /// </summary>
        internal static IReadOnlyList<Route> CommittedAndDormantRoutes()
        {
            if (dormantRoutes.Count == 0)
                return committedRoutes;
            var all = new List<Route>(committedRoutes.Count + dormantRoutes.Count);
            all.AddRange(committedRoutes);
            all.AddRange(dormantRoutes);
            return all;
        }

        // -----------------------------------------------------------------
        // M6 candidate intent helper: dismissed route-candidate trees.
        // -----------------------------------------------------------------

        /// <summary>
        /// Tree ids the player dismissed as route candidates (M6 candidate
        /// intent helper). A dismissed tree is skipped by both
        /// lists of <see cref="RouteCandidateFinder.DeriveCandidatesAndNearMisses(out List{RouteCandidate}, out List{RouteNearMiss})"/> - the tree
        /// disappears from the whole Candidates section - until restored from
        /// the Logistics window's Dismissed subsection. UI-intent state only:
        /// dismissing has no route / ledger effect and is always reversible.
        /// The flag deliberately lives HERE in the consuming logistics domain,
        /// NOT on the RecordingTree schema. Persisted sparse through
        /// <see cref="SaveRoutesTo"/> / <see cref="LoadRoutesFrom"/> (an empty
        /// set writes nothing); stale ids of deleted / pruned trees are swept
        /// at load via <see cref="SweepStaleDismissedCandidates"/>. Pure
        /// id-membership - no committed-recording / ledger read.
        /// </summary>
        private static readonly HashSet<string> dismissedCandidateTreeIds =
            new HashSet<string>(StringComparer.Ordinal);

        /// <summary>
        /// Live view of the dismissed candidate tree ids, consumed by the
        /// finder's skip check and the Logistics window's Dismissed subsection.
        /// Treat as read-only: mutate ONLY through
        /// <see cref="DismissCandidateTree"/> / <see cref="RestoreCandidateTree"/>
        /// so every change is logged and stays reversible.
        /// </summary>
        internal static HashSet<string> DismissedCandidateTreeIds => dismissedCandidateTreeIds;

        /// <summary>True when <paramref name="treeId"/> is currently dismissed as a route candidate.</summary>
        internal static bool IsCandidateDismissed(string treeId)
        {
            return !string.IsNullOrEmpty(treeId) && dismissedCandidateTreeIds.Contains(treeId);
        }

        /// <summary>
        /// Dismiss a tree as a route candidate: it vanishes from the Candidates
        /// AND near-miss lists on the next finder pass. Reversible any time via
        /// <see cref="RestoreCandidateTree"/>; no route / ledger effect. Returns
        /// true when the id was newly added; a null/empty id (Warn) or an
        /// already-dismissed id (Verbose) is a no-op returning false.
        /// </summary>
        internal static bool DismissCandidateTree(string treeId, string displayName)
        {
            // A flight saved as several missions is offered, and dismissed, by its last one.
            treeId = JoinedTreeId.LastTreeId(treeId);
            if (string.IsNullOrEmpty(treeId))
            {
                ParsekLog.Warn(Tag, "DismissCandidateTree: null or empty tree id - ignored");
                return false;
            }
            if (!dismissedCandidateTreeIds.Add(treeId))
            {
                ParsekLog.Verbose(Tag, $"DismissCandidateTree: tree {treeId} already dismissed - no-op");
                return false;
            }
            ParsekLog.Info(Tag,
                $"Candidate dismissed treeId={treeId} name='{displayName ?? "<null>"}' " +
                $"dismissedCount={dismissedCandidateTreeIds.Count}");
            return true;
        }

        /// <summary>
        /// Restore a previously dismissed candidate tree so the finder offers it
        /// again. Returns true when the id was removed from the dismissed set; a
        /// null/empty id or a not-dismissed id is a no-op returning false (Warn:
        /// the UI only offers Restore for listed ids, so a miss means stale state).
        /// </summary>
        internal static bool RestoreCandidateTree(string treeId, string displayName)
        {
            if (string.IsNullOrEmpty(treeId))
            {
                ParsekLog.Warn(Tag, "RestoreCandidateTree: null or empty tree id - ignored");
                return false;
            }
            if (!dismissedCandidateTreeIds.Remove(treeId))
            {
                ParsekLog.Warn(Tag, $"RestoreCandidateTree: tree {treeId} is not dismissed - no-op");
                return false;
            }
            ParsekLog.Info(Tag,
                $"Candidate restored treeId={treeId} name='{displayName ?? "<null>"}' " +
                $"dismissedCount={dismissedCandidateTreeIds.Count}");
            return true;
        }

        /// <summary>
        /// Drop dismissed-candidate ids whose tree no longer exists in
        /// <paramref name="committedTrees"/> (deleted / pruned since the save was
        /// written). Called from <see cref="LoadRoutesFrom"/> AFTER the set is
        /// loaded - <see cref="ParsekScenario"/> loads routes after recordings,
        /// so the committed trees are already in memory. Pure id-membership
        /// sweep (no committed-recording / ledger read); exposed for direct
        /// xUnit testing. Returns the number of stale ids swept.
        /// </summary>
        internal static int SweepStaleDismissedCandidates(IReadOnlyList<RecordingTree> committedTrees)
        {
            if (dismissedCandidateTreeIds.Count == 0)
                return 0;

            var liveIds = new HashSet<string>(StringComparer.Ordinal);
            int treeCount = committedTrees != null ? committedTrees.Count : 0;
            for (int i = 0; i < treeCount; i++)
            {
                string id = committedTrees[i]?.Id;
                if (!string.IsNullOrEmpty(id))
                    liveIds.Add(id);
            }
            // GC-3: a committed tree kept inert (another schema generation) still exists.
            InertRecordingTrees.AddTreeIdsTo(liveIds);

            int before = dismissedCandidateTreeIds.Count;
            dismissedCandidateTreeIds.RemoveWhere(id => !liveIds.Contains(id));
            int swept = before - dismissedCandidateTreeIds.Count;
            ParsekLog.Verbose(Tag,
                $"SweepStaleDismissedCandidates: swept={swept} " +
                $"kept={dismissedCandidateTreeIds.Count} committedTrees={treeCount}");
            return swept;
        }

        // -----------------------------------------------------------------
        // M6 Record-Supply-Run helper: prompted route-candidate trees.
        // -----------------------------------------------------------------

        /// <summary>
        /// Tree ids the commit-time Record-Supply-Run prompt has already fired
        /// for (M6 helper, design section 17: "v1 should automatically prompt
        /// after eligible committed runs"). Guarantees the prompt fires AT MOST
        /// ONCE per tree across sessions: a re-commit of the same tree (switch
        /// segment merge, re-fly merge) never re-prompts. Mirrors the
        /// dismissed-candidate set exactly: lives HERE in the consuming
        /// logistics domain (NOT on the RecordingTree schema), persisted sparse
        /// through <see cref="SaveRoutesTo"/> / <see cref="LoadRoutesFrom"/>
        /// (an empty set writes nothing, so saves without prompts stay
        /// byte-identical), stale ids swept at load via
        /// <see cref="SweepStalePromptedCandidates"/>. Pure id-membership.
        /// </summary>
        private static readonly HashSet<string> promptedCandidateTreeIds =
            new HashSet<string>(StringComparer.Ordinal);

        /// <summary>
        /// Live view of the prompted candidate tree ids, consumed by
        /// <see cref="RouteRunPrompt"/>'s decision predicate. Treat as
        /// read-only: mutate ONLY through <see cref="MarkCandidatePrompted"/>
        /// so every change is logged.
        /// </summary>
        internal static HashSet<string> PromptedCandidateTreeIds => promptedCandidateTreeIds;

        /// <summary>True when the Record-Supply-Run prompt already fired for <paramref name="treeId"/>.</summary>
        internal static bool IsCandidatePrompted(string treeId)
        {
            return !string.IsNullOrEmpty(treeId) && promptedCandidateTreeIds.Contains(treeId);
        }

        /// <summary>
        /// Record that the Record-Supply-Run prompt fired for a tree so it
        /// never fires again (persisted). Returns true when the id was newly
        /// added; a null/empty id (Warn) or an already-recorded id (Verbose)
        /// is a no-op returning false.
        /// </summary>
        internal static bool MarkCandidatePrompted(string treeId, string displayName)
        {
            if (string.IsNullOrEmpty(treeId))
            {
                ParsekLog.Warn(Tag, "MarkCandidatePrompted: null or empty tree id - ignored");
                return false;
            }
            if (!promptedCandidateTreeIds.Add(treeId))
            {
                ParsekLog.Verbose(Tag, $"MarkCandidatePrompted: tree {treeId} already prompted - no-op");
                return false;
            }
            ParsekLog.Info(Tag,
                $"Candidate prompted treeId={treeId} name='{displayName ?? "<null>"}' " +
                $"promptedCount={promptedCandidateTreeIds.Count}");
            return true;
        }

        /// <summary>
        /// Drop prompted-candidate ids whose tree no longer exists in
        /// <paramref name="committedTrees"/> (deleted / pruned since the save
        /// was written). Same contract and call site as
        /// <see cref="SweepStaleDismissedCandidates"/>. Returns the number of
        /// stale ids swept.
        /// </summary>
        internal static int SweepStalePromptedCandidates(IReadOnlyList<RecordingTree> committedTrees)
        {
            if (promptedCandidateTreeIds.Count == 0)
                return 0;

            var liveIds = new HashSet<string>(StringComparer.Ordinal);
            int treeCount = committedTrees != null ? committedTrees.Count : 0;
            for (int i = 0; i < treeCount; i++)
            {
                string id = committedTrees[i]?.Id;
                if (!string.IsNullOrEmpty(id))
                    liveIds.Add(id);
            }
            // GC-3: a committed tree kept inert (another schema generation) still exists.
            InertRecordingTrees.AddTreeIdsTo(liveIds);

            int before = promptedCandidateTreeIds.Count;
            promptedCandidateTreeIds.RemoveWhere(id => !liveIds.Contains(id));
            int swept = before - promptedCandidateTreeIds.Count;
            ParsekLog.Verbose(Tag,
                $"SweepStalePromptedCandidates: swept={swept} " +
                $"kept={promptedCandidateTreeIds.Count} committedTrees={treeCount}");
            return swept;
        }

        // -----------------------------------------------------------------
        // M4b Phase B2 (plan D11 / OQ7): RAM-only cargo escrow.
        // -----------------------------------------------------------------

        /// <summary>
        /// M4b Phase B2 (plan D11 / OQ7): the RAM-ONLY cargo escrow map.
        /// Shape: <c>route and run -&gt; vesselPid -&gt; resourceName -&gt; reserved amount</c>.
        /// A per-resource sub-map per <c>(routeId, pid)</c> so a depot can reserve
        /// LiquidFuel and Oxidizer against the same source vessel independently.
        ///
        /// <para><b>NOT serialized.</b> Untouched by <see cref="SaveRoutesTo"/> /
        /// <see cref="LoadRoutesFrom"/>; a loaded route carries no escrow. The
        /// reservation is a within-tick / dispatch-to-window-phase guard recomputed
        /// from pending route state on the next <see cref="RouteOrchestrator.Tick(double)"/>,
        /// so it need not survive a scene change (cleared at the four lifecycle
        /// sites below). The recompute is real for the MULTI-STOP path: a
        /// <c>dispatchAlready</c> resume of an in-flight cycle whose escrow was cleared
        /// re-establishes the still-un-fired windows' reservation
        /// (<see cref="RouteOrchestrator.ReEstablishEscrowForUnfiredWindows"/>, M4b B3
        /// C1), idempotent via <see cref="HasEscrow"/>. A ship that has left and not reached
        /// its first dock reserves nothing of its own: a competing run's gate counts it at that
        /// moment (<c>RouteOrchestrator.CheckRunEligibility</c>).</para>
        ///
        /// <para><b>Pure RAM - reads NO ERS/ELS.</b> The escrow holds nothing from
        /// the committed-recording set or the ledger action list; it is a plain
        /// reservation counter (routeId/pid/resource -&gt; double), so it passes the
        /// ERS/ELS grep gate (<c>scripts/grep-audit-ers-els.ps1</c>) with no
        /// allowlist entry.</para>
        ///
        /// <para><b>DROP-not-revert.</b> Escrow has no route event; the physical
        /// debit's revert is the rewind quicksave + event-log replay keys. The
        /// clear sites only RELEASE reservations.</para>
        /// </summary>
        private static readonly Dictionary<EscrowRun, Dictionary<uint, Dictionary<string, double>>>
            cargoEscrow = new Dictionary<EscrowRun, Dictionary<uint, Dictionary<string, double>>>();

        /// <summary>
        /// Whose reservation it is: a run of a route, so two ships of one route in the air at once
        /// hold their cargo against each other too. A null run stands for the route as a whole: a
        /// caller that names no run reads and drops every run of its route.
        /// </summary>
        private readonly struct EscrowRun : IEquatable<EscrowRun>
        {
            internal readonly string RouteId;
            internal readonly string RunId;

            internal EscrowRun(string routeId, string runId)
            {
                RouteId = routeId;
                RunId = runId;
            }

            /// <summary>True when the reservation is <paramref name="runId"/>'s own (a null run on
            /// either side matches every run of the route).</summary>
            internal bool BelongsTo(string routeId, string runId) =>
                string.Equals(RouteId, routeId, StringComparison.Ordinal)
                && (runId == null || RunId == null || string.Equals(RunId, runId, StringComparison.Ordinal));

            public bool Equals(EscrowRun other) =>
                string.Equals(RouteId, other.RouteId, StringComparison.Ordinal)
                && string.Equals(RunId, other.RunId, StringComparison.Ordinal);

            public override bool Equals(object obj) => obj is EscrowRun other && Equals(other);

            public override int GetHashCode() =>
                (RouteId == null ? 0 : StringComparer.Ordinal.GetHashCode(RouteId)) * 397
                ^ (RunId == null ? 0 : StringComparer.Ordinal.GetHashCode(RunId));
        }

        private static List<EscrowRun> EscrowRunsOf(string routeId, string runId)
        {
            List<EscrowRun> found = null;
            foreach (EscrowRun run in cargoEscrow.Keys)
                if (run.BelongsTo(routeId, runId))
                    (found = found ?? new List<EscrowRun>()).Add(run);
            return found;
        }

        /// <summary>
        /// Add a route. Idempotent on <see cref="Route.Id"/>: a second call
        /// with the same Id logs a Warn and does NOT replace the existing
        /// entry. Callers wanting replace semantics must remove-then-add.
        /// </summary>
        internal static void AddRoute(Route route)
        {
            if (route == null)
            {
                ParsekLog.Warn(Tag, "AddRoute: null route — ignored");
                return;
            }
            if (string.IsNullOrEmpty(route.Id))
            {
                ParsekLog.Warn(Tag, "AddRoute: route with empty Id — ignored");
                return;
            }

            for (int i = 0; i < committedRoutes.Count; i++)
            {
                if (string.Equals(committedRoutes[i].Id, route.Id, System.StringComparison.Ordinal))
                {
                    ParsekLog.Warn(Tag,
                        $"AddRoute: duplicate id={ShortId(route.Id)} (full={route.Id}); " +
                        "keeping the original entry. Callers wanting replace semantics " +
                        "must RemoveRoute first, then AddRoute.");
                    return;
                }
            }

            // Route-timeline events: stamp the creation UT once, at the moment the
            // route is committed to the store. Never rewritten (a reload re-adds
            // routes with the persisted value already set). -1 stays when the live
            // UT cannot be resolved (off-Unity context, e.g. unit tests).
            if (route.CreatedUT < 0.0)
                route.CreatedUT = TryReadLiveUniversalTime();

            committedRoutes.Add(route);
            int stopCount = route.Stops != null ? route.Stops.Count : 0;
            ParsekLog.Info(Tag,
                $"Route {ShortId(route.Id)} added: status={route.Status} stops={stopCount} " +
                $"createdUT={route.CreatedUT.ToString("R", System.Globalization.CultureInfo.InvariantCulture)}");
        }

        /// <summary>
        /// Defensive live-UT read for the <see cref="AddRoute"/> creation stamp:
        /// returns -1 when Planetarium is unavailable (early load, off-Unity test
        /// context), mirroring the <c>RouteOrchestrator.TryPause</c> pattern.
        /// </summary>
        private static double TryReadLiveUniversalTime()
        {
            try
            {
                return Planetarium.GetUniversalTime();
            }
            catch (System.Exception ex)
            {
                ParsekLog.Verbose(Tag,
                    $"AddRoute: live UT resolution threw {ex.GetType().Name}; createdUT stays -1");
                return -1.0;
            }
        }

        /// <summary>
        /// Remove a route by Id. Returns true on removal, false on miss or on
        /// an empty/null id (both logged at Warn).
        /// </summary>
        internal static bool RemoveRoute(string id)
        {
            if (string.IsNullOrEmpty(id))
            {
                ParsekLog.Warn(Tag, "RemoveRoute: null or empty id — ignored");
                return false;
            }

            for (int i = 0; i < committedRoutes.Count; i++)
            {
                if (string.Equals(committedRoutes[i].Id, id, System.StringComparison.Ordinal))
                {
                    // A route deleted between a window that took cargo and the window that
                    // delivers it abandons that cycle: nothing returns the taken cargo and
                    // the undelivered windows never fire. Say so before the route is gone.
                    string abandoned = DescribeAbandonedCycle(committedRoutes[i], RouteEventLog.Events);
                    if (abandoned != null)
                        ParsekLog.Info(Tag, $"RemoveRoute: route {ShortId(id)} removed mid-cycle: {abandoned}");
                    committedRoutes.RemoveAt(i);
                    // M4b Phase B2: a removed / tombstoned route drops its whole
                    // escrow reservation so a competing route's available amount
                    // rises back. DROP-not-revert: this hooks RemoveRoute (not
                    // SupersedeCommit) because a reservation is reserve-and-released
                    // within one EmitLoopCycle and essentially never live across a
                    // tombstone - belt-and-suspenders. No-op when none held.
                    DropRouteEscrow(id);
                    // M4c: clear any partner's dangling round-trip back-reference at
                    // the removed route. The partner gate bypasses an unresolved
                    // partner at runtime (RouteDispatchEvaluator), so this never
                    // crashes, but the stale LinkedRouteId would persist through the
                    // codec round-trip; null it and reset the partner's alternation
                    // cursor so a future re-link starts from the clean seed state. The
                    // O(n) scan also catches a one-sided half-link left by a bug.
                    int unlinkedPartners = 0;
                    for (int j = 0; j < committedRoutes.Count; j++)
                    {
                        Route other = committedRoutes[j];
                        if (other != null
                            && string.Equals(other.LinkedRouteId, id, System.StringComparison.Ordinal))
                        {
                            other.LinkedRouteId = null;
                            other.LastConsumedPartnerCycle = 0;
                            unlinkedPartners++;
                        }
                    }
                    ParsekLog.Info(Tag, $"Route {ShortId(id)} removed"
                        + (unlinkedPartners > 0
                            ? $" (cleared {unlinkedPartners} round-trip partner link(s))"
                            : string.Empty));
                    return true;
                }
            }

            ParsekLog.Warn(Tag, $"RemoveRoute: route {ShortId(id)} not found (full={id})");
            return false;
        }

        /// <summary>
        /// True when the route's open cycle (<see cref="DescribeAbandonedCycle"/>'s rule) has
        /// taken cargo from a source (an origin debit or a pickup row) and still has some of it
        /// aboard: a removal now loses that. The Logistics delete confirm reads it to name
        /// that loss (owner ruling 2026-11-20). Pure over its inputs.
        /// </summary>
        internal static bool HasUndeliveredCargoInOpenCycle(Route route, IReadOnlyList<RouteEvent> events)
        {
            if (route == null || string.IsNullOrEmpty(route.Id) || events == null)
                return false;
            foreach (string cycleId in RouteOrchestrator.OpenRunIds(route, dropped: true))
                if (TryReadOpenCycle(route, cycleId, events, out int debits, out int pickups, out _)
                    && debits + pickups > 0
                    && RouteRunCargo.FromRows(route, cycleId, events).AnythingAboard)
                    return true;
            return false;
        }

        /// <summary>
        /// The open cycle a route removal abandons, or null when none is open. A cycle is
        /// open when its id (<c>cycle-{Completed+Skipped}</c>, the id every emitter stamps)
        /// carries a <see cref="RouteEventType.RouteDispatched"/> row: completion or a skip
        /// advances the counters, so a finished cycle's id is never the current one. The
        /// summary counts the cycle's origin debits, pickups and deliveries so the log
        /// shows how much cargo had left its sources undelivered. Pure over its inputs.
        /// </summary>
        internal static string DescribeAbandonedCycle(Route route, IReadOnlyList<RouteEvent> events)
        {
            if (route == null || string.IsNullOrEmpty(route.Id) || events == null)
                return null;
            var ic = CultureInfo.InvariantCulture;
            var runs = new List<string>();
            foreach (string cycleId in RouteOrchestrator.OpenRunIds(route, dropped: true))
                if (TryReadOpenCycle(route, cycleId, events, out int debits, out int pickups, out int deliveries))
                    runs.Add($"cycle={cycleId} originDebits={debits.ToString(ic)} pickups={pickups.ToString(ic)} " +
                        $"deliveries={deliveries.ToString(ic)}");
            return runs.Count == 0 ? null
                : string.Join(", ", runs) + "; cargo already taken is not returned and the " +
                  "undelivered windows never fire";
        }

        // The row counts of a run; false when it has no dispatch row.
        private static bool TryReadOpenCycle(Route route, string cycleId, IReadOnlyList<RouteEvent> events,
            out int debits, out int pickups, out int deliveries)
        {
            debits = 0;
            pickups = 0;
            deliveries = 0;
            bool dispatched = false;
            for (int i = 0; i < events.Count; i++)
            {
                RouteEvent e = events[i];
                if (e == null
                    || !string.Equals(e.RouteId, route.Id, StringComparison.Ordinal)
                    || !string.Equals(e.RouteCycleId, cycleId, StringComparison.Ordinal))
                    continue;
                switch (e.Type)
                {
                    case RouteEventType.RouteDispatched: dispatched = true; break;
                    case RouteEventType.RouteCargoDebited: debits++; break;
                    case RouteEventType.RouteCargoPickedUp: pickups++; break;
                    case RouteEventType.RouteCargoDelivered: deliveries++; break;
                }
            }
            return dispatched;
        }

        /// <summary>
        /// Look up a route by Id. Silent on both hit and miss — callers
        /// decide whether to log absence as a warning.
        /// </summary>
        internal static bool TryGetRoute(string id, out Route route)
        {
            if (string.IsNullOrEmpty(id))
            {
                route = null;
                return false;
            }

            for (int i = 0; i < committedRoutes.Count; i++)
            {
                if (string.Equals(committedRoutes[i].Id, id, System.StringComparison.Ordinal))
                {
                    route = committedRoutes[i];
                    return true;
                }
            }

            route = null;
            return false;
        }

        /// <summary>
        /// M4c (plan D12 / OQ8): link two routes as a round-trip pair. Sets BOTH
        /// routes' <see cref="Route.LinkedRouteId"/> to point at each other — the
        /// partner gate (<see cref="RouteDispatchEvaluator.PartnerConstraintSatisfied"/>)
        /// resolves the partner only by the LOCAL route's <c>LinkedRouteId</c>, so a
        /// one-sided link would let the partner free-run; the link must be mutual.
        /// Resets BOTH <see cref="Route.LastConsumedPartnerCycle"/> to the 0 default
        /// (the clean cold start): the engine's deadlock seed
        /// (<see cref="RouteDispatchEvaluator.IsChainSeed"/>, lower
        /// <see cref="Route.DispatchPriority"/> then ordinal Id) deterministically
        /// picks which side dispatches first, so the mutator never hand-seeds an
        /// order.
        ///
        /// <para>Rejects (logged Warn, returns false): a null/empty id, a self-link
        /// (<paramref name="idA"/> == <paramref name="idB"/>), an unknown id, or a
        /// route already linked to a DIFFERENT partner (no 3-way chains — the gate
        /// has no concept of more than one partner). Re-linking the SAME already-correct
        /// pair is an idempotent no-op success that PRESERVES the live cursors.</para>
        ///
        /// <para>Edge case: linking two routes that have BOTH already completed cycles
        /// (the player can no longer link routes, owner ruling 2027-01-01; a dormant pair
        /// coming back and the test seam still do) resets both cursors to 0 while neither is at
        /// CompletedCycles 0, so the deadlock seed does not fire and both routes are
        /// momentarily un-gated — the pair may run one overlapping cycle before
        /// alternation self-corrects (the dispatch advance snaps each cursor up). This
        /// is benign (one extra simultaneous out-and-back, never a persistent break) and
        /// is the accepted cost of the "reset to 0, never hand-seed which side goes
        /// first" contract.</para>
        /// </summary>
        internal static bool LinkRoutes(string idA, string idB)
        {
            if (string.IsNullOrEmpty(idA) || string.IsNullOrEmpty(idB))
            {
                ParsekLog.Warn(Tag, "LinkRoutes: null or empty id — ignored");
                return false;
            }
            if (string.Equals(idA, idB, System.StringComparison.Ordinal))
            {
                ParsekLog.Warn(Tag, $"LinkRoutes: cannot link route {ShortId(idA)} to itself — ignored");
                return false;
            }
            if (!TryGetRoute(idA, out Route a) || !TryGetRoute(idB, out Route b))
            {
                ParsekLog.Warn(Tag,
                    $"LinkRoutes: route {ShortId(idA)} or {ShortId(idB)} not found — ignored");
                return false;
            }

            // Guard against re-pointing an already-linked route (would orphan a third
            // route's back-reference / create an inconsistent chain). Re-linking to
            // the SAME partner is an idempotent no-op success.
            bool aLinkedElsewhere = !string.IsNullOrEmpty(a.LinkedRouteId)
                && !string.Equals(a.LinkedRouteId, idB, System.StringComparison.Ordinal);
            bool bLinkedElsewhere = !string.IsNullOrEmpty(b.LinkedRouteId)
                && !string.Equals(b.LinkedRouteId, idA, System.StringComparison.Ordinal);
            if (aLinkedElsewhere || bLinkedElsewhere)
            {
                ParsekLog.Warn(Tag,
                    $"LinkRoutes: {ShortId(idA)} or {ShortId(idB)} already linked to a different route — unlink first; ignored");
                return false;
            }

            // Idempotent re-link of the SAME pair that is ALREADY correctly bidirectional
            // is a true no-op: do NOT zero the live alternation cursors (that would
            // reintroduce a one-cycle double-dispatch on an actively-alternating pair).
            // A one-sided half-link (one endpoint null / mismatched) does NOT match this
            // guard and falls through to the mutation below, which repairs it.
            if (string.Equals(a.LinkedRouteId, idB, System.StringComparison.Ordinal)
                && string.Equals(b.LinkedRouteId, idA, System.StringComparison.Ordinal))
            {
                ParsekLog.Verbose(Tag,
                    $"LinkRoutes: {ShortId(idA)} <-> {ShortId(idB)} already linked — no-op (cursors preserved)");
                return true;
            }

            a.LinkedRouteId = b.Id;
            b.LinkedRouteId = a.Id;
            a.LastConsumedPartnerCycle = 0;
            b.LastConsumedPartnerCycle = 0;
            ParsekLog.Info(Tag,
                $"Route {ShortId(idA)} <-> {ShortId(idB)} linked as round-trip (cursors reset; seed breaks the cold-start deadlock)");
            return true;
        }

        /// <summary>
        /// M4c: break a round-trip link. Clears <paramref name="id"/>'s
        /// <see cref="Route.LinkedRouteId"/> and, when the partner still points back
        /// at this route, the partner's too, resetting BOTH
        /// <see cref="Route.LastConsumedPartnerCycle"/> to 0 so a future re-link
        /// starts from the clean seed state. The back-pointer equality guard avoids
        /// clobbering a partner that was re-linked elsewhere. Returns true when the
        /// route was linked and is now unlinked; false (logged) on a null/empty id,
        /// an unknown id, or an already-unlinked route.
        /// </summary>
        internal static bool UnlinkRoute(string id)
        {
            if (string.IsNullOrEmpty(id))
            {
                ParsekLog.Warn(Tag, "UnlinkRoute: null or empty id — ignored");
                return false;
            }
            if (!TryGetRoute(id, out Route route))
            {
                ParsekLog.Warn(Tag, $"UnlinkRoute: route {ShortId(id)} not found — ignored");
                return false;
            }

            string partnerId = route.LinkedRouteId;
            if (string.IsNullOrEmpty(partnerId))
            {
                ParsekLog.Verbose(Tag, $"UnlinkRoute: route {ShortId(id)} is not linked — no-op");
                return false;
            }

            route.LinkedRouteId = null;
            route.LastConsumedPartnerCycle = 0;
            if (TryGetRoute(partnerId, out Route partner)
                && string.Equals(partner.LinkedRouteId, id, System.StringComparison.Ordinal))
            {
                partner.LinkedRouteId = null;
                partner.LastConsumedPartnerCycle = 0;
                ParsekLog.Info(Tag,
                    $"Route {ShortId(id)} <-> {ShortId(partnerId)} unlinked (both cursors reset)");
            }
            else
            {
                ParsekLog.Info(Tag,
                    $"Route {ShortId(id)} unlinked from {ShortId(partnerId)} (partner missing or did not point back)");
            }
            return true;
        }

        // -----------------------------------------------------------------
        // Dormant routes (rewind-visibility extension)
        // -----------------------------------------------------------------

        /// <summary>
        /// Rewind seam: wholesale-replaces BOTH route lists with the
        /// classified results from <c>RouteRewindClassifier.Classify</c>
        /// (called by <c>ReconciliationBundle.Restore(cutoff)</c>). Mirrors
        /// the bundle's replace-not-merge contract for recordings. Null lists
        /// install empty.
        /// </summary>
        internal static void InstallRoutesAtRewind(List<Route> committed, List<Route> dormant)
        {
            int prevCommitted = committedRoutes.Count;
            int prevDormant = dormantRoutes.Count;
            committedRoutes.Clear();
            dormantRoutes.Clear();
            if (committed != null)
                committedRoutes.AddRange(committed);
            if (dormant != null)
                dormantRoutes.AddRange(dormant);
            ParsekLog.Info(Tag,
                $"InstallRoutesAtRewind: committed {prevCommitted}->{committedRoutes.Count} " +
                $"dormant {prevDormant}->{dormantRoutes.Count}");
        }

        /// <summary>
        /// Materializes every dormant route whose creation point the timeline
        /// has reached (rewind-visibility extension). Called from the very top
        /// of <c>RouteOrchestrator.Tick</c> (BEFORE the committed-count early
        /// return, so a save whose only routes are dormant still
        /// materializes); ~1 Hz, all scenes. Early-returns on an empty list.
        ///
        /// <para>Per due route: DROP when a committed route occupies any of
        /// its source trees (the player re-created a route over that tree
        /// during the re-fly - live intent wins); otherwise reset-to-fresh
        /// (<c>RouteRewindClassifier.ResetToFreshForMaterialize</c>, Status
        /// Paused), re-link the round-trip pair via <see cref="LinkRoutes"/>
        /// when the former partner is present, add, clear any manual loop the
        /// tree acquired during the re-fly, and revalidate sources so a
        /// superseded tree surfaces as MissingSourceRecording instead of
        /// silently pretending health. A route a Re-Fly or a rewind put to sleep while
        /// it was running (<see cref="Route.RunsWhenBack"/>) is switched on as of its
        /// creation UT, not the tick's: at high warp a tick comes long after it,
        /// and the runs between are owed.</para>
        /// </summary>
        /// <returns>Number of routes materialized this pass.</returns>
        internal static int MaterializeDueDormantRoutes(double currentUT)
        {
            if (dormantRoutes.Count == 0)
                return 0;

            List<Route> due = null;
            for (int i = 0; i < dormantRoutes.Count; i++)
            {
                Route r = dormantRoutes[i];
                if (r != null && RouteRewindClassifier.IsDormantRouteDue(r, currentUT))
                {
                    if (due == null) due = new List<Route>();
                    due.Add(r);
                }
            }
            if (due == null)
                return 0;

            int materialized = 0;
            int droppedOccupied = 0;
            int switchedOn = 0;
            var materializedNames = new List<string>();
            var back = new List<KeyValuePair<Route, bool>>();
            // Processing order is dormant-list order (= classify order). Two
            // dormant entries sharing one source tree (a deep-rewind sleeper
            // plus a newer dormant twin) resolve first-in-list-wins: the first
            // materializes, the second occupancy-drops. Deterministic; recency
            // of player intent is deliberately not ranked.
            for (int i = 0; i < due.Count; i++)
            {
                Route route = due[i];
                dormantRoutes.Remove(route);

                if (RouteRewindClassifier.IsTreeOccupied(route, committedRoutes))
                {
                    droppedOccupied++;
                    ParsekLog.Info(Tag,
                        $"Materialize: dormant route {ShortId(route.Id)} '{route.Name ?? "<unnamed>"}' " +
                        "DROPPED - a committed route occupies its source tree (live intent wins)");
                    continue;
                }

                // Former-partner hint: re-link when the partner is committed or
                // co-materializing this pass (LinkRoutes resets both cursors and
                // enforces mutuality); otherwise sever the hint.
                string partnerHint = route.LinkedRouteId;
                route.LinkedRouteId = null;

                bool runsAgain = route.RunsWhenBack;
                route.RunsWhenBack = false;
                RouteRewindClassifier.ResetToFreshForMaterialize(route);
                int countBeforeAdd = committedRoutes.Count;
                AddRoute(route);
                if (committedRoutes.Count == countBeforeAdd)
                {
                    // AddRoute rejected (duplicate id - unreachable via the
                    // classify/load dedupes, but the count/notify must follow
                    // the add's actual outcome, not assume it).
                    ParsekLog.Warn(Tag,
                        $"Materialize: AddRoute rejected dormant route {ShortId(route.Id)} - skipped");
                    continue;
                }
                materialized++;
                materializedNames.Add(route.Name ?? ShortId(route.Id));

                if (!string.IsNullOrEmpty(partnerHint))
                {
                    // The partner may be committed already, or later in `due`
                    // (in which case this LinkRoutes fails on the unknown id and
                    // the partner's own pass re-links using ITS hint).
                    if (TryGetRoute(partnerHint, out _))
                        LinkRoutes(route.Id, partnerHint);
                    else
                        ParsekLog.Verbose(Tag,
                            $"Materialize: route {ShortId(route.Id)} former partner " +
                            $"{ShortId(partnerHint)} not committed (yet) - link severed or deferred to partner's pass");
                }

                // A manual loop acquired by the tree during the re-fly must not
                // co-drive it once the route binds again (mirror of the create
                // paths).
                RouteTreeGuard.ForceClearManualLoopForRoute(route, currentUT);

                // Before the revalidation below, so a route whose recordings are gone recovers to
                // running and not to paused.
                bool isOn = runsAgain && RouteOrchestrator.TryActivate(
                    route, route.CreatedUT, RouteOrchestrator.RunningBeforeGoingBackReason);
                if (isOn)
                    switchedOn++;
                back.Add(new KeyValuePair<Route, bool>(route, isOn));
            }

            if (materialized > 0)
            {
                // Live pass: currentUT is the orchestrator tick's live UT
                // (>= every materialized route's CreatedUT), so a materialized
                // route whose sources were superseded during the re-fly stamps
                // its AutoPause:MissingSourceRecording row at the correct
                // timeline position (route-timeline events).
                RevalidateSources("dormant-materialize", currentUT);
                // After the check: a route it stopped is not running.
                foreach (KeyValuePair<Route, bool> entry in back)
                    PostMaterializeScreenMessage(
                        entry.Key, entry.Value && !IsSourceProblemStatus(entry.Key.Status));
                ParsekLog.Info(Tag,
                    $"Materialize: {materialized} dormant route(s) materialized at " +
                    $"ut={currentUT.ToString("R", System.Globalization.CultureInfo.InvariantCulture)} " +
                    $"({string.Join(", ", materializedNames)}); {droppedOccupied} dropped occupied; " +
                    $"{dormantRoutes.Count} still dormant" +
                    (switchedOn > 0 ? $"; {switchedOn} switched back on" : string.Empty));
            }
            else if (droppedOccupied > 0)
            {
                ParsekLog.Info(Tag,
                    $"Materialize: 0 materialized, {droppedOccupied} dropped occupied; " +
                    $"{dormantRoutes.Count} still dormant");
            }
            return materialized;
        }

        /// <summary>
        /// Remove a dormant route by Id (the Logistics window's Dormant-section
        /// Delete). Returns true on removal, false on miss or on an empty/null
        /// id (both logged at Warn). No partner-link hygiene is needed: dormant
        /// entries were severed two-sidedly at classify time (no committed route
        /// points at a dormant one; a dormant twin's former-partner hint fails
        /// its <see cref="TryGetRoute"/> lookup at materialize and severs
        /// gracefully). Escrow: a route entering the dormant list should hold
        /// none (the rewind's scene switch clears all escrow), but the removal
        /// drops its reservation defensively anyway so this method's hygiene is
        /// self-contained rather than dependent on the clear-site ordering -
        /// idempotent no-op when nothing is held.
        /// </summary>
        internal static bool RemoveDormantRoute(string id)
        {
            if (string.IsNullOrEmpty(id))
            {
                ParsekLog.Warn(Tag, "RemoveDormantRoute: null or empty id - ignored");
                return false;
            }

            for (int i = 0; i < dormantRoutes.Count; i++)
            {
                Route r = dormantRoutes[i];
                if (r != null && string.Equals(r.Id, id, System.StringComparison.Ordinal))
                {
                    dormantRoutes.RemoveAt(i);
                    DropRouteEscrow(id);
                    ParsekLog.Info(Tag,
                        $"Dormant route {ShortId(id)} removed (deleted before re-materializing); " +
                        $"{dormantRoutes.Count} still dormant");
                    return true;
                }
            }

            ParsekLog.Warn(Tag, $"RemoveDormantRoute: dormant route {ShortId(id)} not found (full={id})");
            return false;
        }

        /// <summary>
        /// Best-effort player notification for a materialized route; guarded
        /// so an off-Unity context (unit tests) never throws.
        /// </summary>
        private static void PostMaterializeScreenMessage(Route route, bool isOn)
        {
            try
            {
                ScreenMessages.PostScreenMessage(
                    $"[Parsek] Supply route '{StockFontText.ForStockUi(route.Name) ?? "<unnamed>"}' available again " +
                    (isOn ? "and running " : "and paused ") + "(timeline reached its creation point)", 6f);
            }
            catch (System.Exception ex)
            {
                ParsekLog.Verbose(Tag,
                    $"Materialize: screen message unavailable ({ex.GetType().Name})");
            }
        }

        /// <summary>
        /// Clear in-memory state. Test seam — production paths should
        /// remove individual routes through <see cref="RemoveRoute"/>.
        /// </summary>
        internal static void ResetForTesting()
        {
            int prevCount = committedRoutes.Count;
            committedRoutes.Clear();
            dormantRoutes.Clear();
            // M4b Phase B2: the escrow is shared static state, so a
            // [Collection("Sequential")] test that reserves must not leak its
            // reservation into the next test. Clear it here alongside the routes.
            int prevEscrowRoutes = cargoEscrow.Count;
            cargoEscrow.Clear();
            // M6: the dismissed-candidate and prompted-candidate sets are
            // shared static state too - a test that dismisses / prompts must
            // not leak the id into the next test.
            int prevDismissed = dismissedCandidateTreeIds.Count;
            dismissedCandidateTreeIds.Clear();
            int prevPrompted = promptedCandidateTreeIds.Count;
            promptedCandidateTreeIds.Clear();
            StateFloorUT = double.NaN;
            // The route tick's catch-up session state (backlog, no-unit stretches) belongs
            // to the routes it ran over.
            RouteOrchestrator.ResetCatchUpStateForTesting();
            ParsekLog.Verbose(Tag,
                $"ResetForTesting prevCount={prevCount} prevEscrowRoutes={prevEscrowRoutes} " +
                $"prevDismissedCandidates={prevDismissed} prevPromptedCandidates={prevPrompted}");
        }

        // -----------------------------------------------------------------
        // M4b Phase B2: escrow lifecycle (reserve / release / drop / clear)
        // + the competing-route net read.
        // -----------------------------------------------------------------

        /// <summary>
        /// Reserve (accumulate) <paramref name="amount"/> of
        /// <paramref name="resourceName"/> against <c>(routeId, pid)</c>. Called at
        /// the all-or-nothing dispatch gate (B3) so a competing higher-priority
        /// route in the same / a later tick (before this route's physical debit)
        /// sees the source's available amount reduced by what this route reserved.
        /// Accumulates: a second reserve on the same key adds to the running total
        /// (e.g. two same-pid windows under <see cref="RouteEndpoint"/> OQ6).
        /// Non-positive amounts and null/empty keys are ignored. Pure RAM.
        /// </summary>
        internal static void ReserveCargo(
            string routeId, uint pid, string resourceName, double amount, string runId = null)
        {
            if (string.IsNullOrEmpty(routeId) || string.IsNullOrEmpty(resourceName))
            {
                ParsekLog.Warn(Tag,
                    $"ReserveCargo: null/empty routeId or resource (routeId={ShortId(routeId)} " +
                    $"resource={resourceName ?? "<null>"}) - ignored");
                return;
            }
            if (!(amount > 0.0))
                return; // nothing to reserve (also filters NaN)

            var run = new EscrowRun(routeId, runId);
            if (!cargoEscrow.TryGetValue(run, out var byPid))
            {
                byPid = new Dictionary<uint, Dictionary<string, double>>();
                cargoEscrow[run] = byPid;
            }
            if (!byPid.TryGetValue(pid, out var byResource))
            {
                byResource = new Dictionary<string, double>(StringComparer.Ordinal);
                byPid[pid] = byResource;
            }
            byResource.TryGetValue(resourceName, out double cur);
            double next = cur + amount;
            byResource[resourceName] = next;

            ParsekLog.Verbose(Tag,
                $"ReserveCargo routeId={ShortId(routeId)} pid={pid.ToString(System.Globalization.CultureInfo.InvariantCulture)} " +
                $"resource={resourceName} amount={amount.ToString("R", System.Globalization.CultureInfo.InvariantCulture)} " +
                $"newTotal={next.ToString("R", System.Globalization.CultureInfo.InvariantCulture)}");
        }

        /// <summary>
        /// Release (subtract) <paramref name="amount"/> of
        /// <paramref name="resourceName"/> from <c>(routeId, pid)</c>. Called at
        /// each window's physical debit (B3): the reservation is consumed as the
        /// cargo physically leaves the source. Clamps at zero and removes the
        /// resource / pid / route entry once it reaches zero so the map stays lean
        /// and a later net read sees no residual. Non-positive amounts and missing
        /// keys are no-ops (logged Verbose). Pure RAM.
        /// </summary>
        internal static void ReleaseCargo(
            string routeId, uint pid, string resourceName, double amount, string runId = null)
        {
            if (string.IsNullOrEmpty(routeId) || string.IsNullOrEmpty(resourceName))
            {
                ParsekLog.Warn(Tag,
                    $"ReleaseCargo: null/empty routeId or resource (routeId={ShortId(routeId)} " +
                    $"resource={resourceName ?? "<null>"}) - ignored");
                return;
            }
            if (!(amount > 0.0))
                return;

            var run = new EscrowRun(routeId, runId);
            if (!cargoEscrow.TryGetValue(run, out var byPid)
                || !byPid.TryGetValue(pid, out var byResource)
                || !byResource.TryGetValue(resourceName, out double cur))
            {
                ParsekLog.Verbose(Tag,
                    $"ReleaseCargo: no reservation to release routeId={ShortId(routeId)} " +
                    $"pid={pid.ToString(System.Globalization.CultureInfo.InvariantCulture)} resource={resourceName} - no-op");
                return;
            }

            double next = cur - amount;
            if (next <= 0.0)
            {
                byResource.Remove(resourceName);
                if (byResource.Count == 0) byPid.Remove(pid);
                if (byPid.Count == 0) cargoEscrow.Remove(run);
                next = 0.0;
            }
            else
            {
                byResource[resourceName] = next;
            }

            ParsekLog.Verbose(Tag,
                $"ReleaseCargo routeId={ShortId(routeId)} pid={pid.ToString(System.Globalization.CultureInfo.InvariantCulture)} " +
                $"resource={resourceName} amount={amount.ToString("R", System.Globalization.CultureInfo.InvariantCulture)} " +
                $"newTotal={next.ToString("R", System.Globalization.CultureInfo.InvariantCulture)}");
        }

        /// <summary>
        /// Drop a route's WHOLE reservation (all pids, all resources) in one shot.
        /// Called when the route is removed / tombstoned / aborted
        /// (<see cref="RemoveRoute"/>) so a competing route's available amount rises
        /// back. DROP-not-revert (plan D11): this only releases the reservation; the
        /// physical debit (if any already fired) is reverted by the rewind quicksave
        /// + event-log replay, never here. A no-op when the route holds no escrow. Pure RAM.
        /// <paramref name="reservedAgain"/>: the run goes on and reserves again at once, so the
        /// line is verbose. <paramref name="runId"/>: only that run's reservation, the route's other
        /// ships keep theirs; null drops them all.
        /// </summary>
        internal static void DropRouteEscrow(string routeId, bool reservedAgain = false, string runId = null)
        {
            if (string.IsNullOrEmpty(routeId))
                return;
            List<EscrowRun> runs = EscrowRunsOf(routeId, runId);
            if (runs == null)
                return;

            int pids = 0;
            int resourceEntries = 0;
            foreach (EscrowRun run in runs)
            {
                foreach (var kv in cargoEscrow[run])
                    resourceEntries += kv.Value != null ? kv.Value.Count : 0;
                pids += cargoEscrow[run].Count;
                cargoEscrow.Remove(run);
            }

            string line =
                $"DropRouteEscrow routeId={ShortId(routeId)} droppedPids={pids} droppedResourceEntries={resourceEntries}";
            if (reservedAgain)
                ParsekLog.Verbose(Tag, line + " (reserved again for the stops ahead)");
            else
                ParsekLog.Info(Tag, line);
        }

        /// <summary>
        /// Clear ALL escrow reservations (every route). Wired at the lifecycle
        /// boundaries where the in-cycle reservation is recomputed next tick:
        /// any within-game scene change (<c>onGameSceneSwitchRequested</c>) and game
        /// unload (<see cref="ParsekScenario.OnMainMenuTransition"/>). For a multi-stop
        /// cycle interrupted mid-flight the next tick's pre-pass
        /// (<see cref="RouteOrchestrator.ReEstablishInFlightCycleEscrow"/>) re-establishes
        /// the un-fired windows' hold before any route runs; the single-stop path
        /// has no dispatch-to-debit gap to recompute. DROP-not-revert. Pure RAM.
        /// </summary>
        internal static void ClearAllEscrow(string reason)
        {
            int prevRoutes = cargoEscrow.Count;
            if (prevRoutes == 0)
                return; // common case: nothing reserved, stay quiet (cheap no-op)
            cargoEscrow.Clear();
            ParsekLog.Info(Tag,
                $"ClearAllEscrow reason={reason ?? "<none>"} clearedRoutes={prevRoutes}");
        }

        /// <summary>
        /// M4b Phase B2 NET semantics (plan D11): the amount of
        /// <paramref name="resourceName"/> on <paramref name="pid"/> that route
        /// <paramref name="forRouteId"/> may rely on = live stored MINUS the sum of
        /// reservations held by EVERY OTHER route on that pid+resource. A route does
        /// NOT subtract its OWN reservation (it owns what it reserved). This is the
        /// competing-route protection: route A reserves 100 from depot X at dispatch;
        /// route B gating X in the same / a later tick (before A's physical debit)
        /// sees X's available reduced by A's 100, so B cannot double-claim it.
        ///
        /// <para>Returns the total OTHER-route reservation to subtract (>= 0). The
        /// caller wraps its live stored-amount reader as
        /// <c>name =&gt; max(0, liveReader(name) - OtherRoutesReservedFor(routeId, pid, name))</c>.
        /// Pure RAM - reads only the escrow dict.</para>
        /// <paramref name="forRunId"/>: the run that asks, whose route's other ships count as others.
        /// </summary>
        internal static double OtherRoutesReservedFor(
            string forRouteId, uint pid, string resourceName, string forRunId = null)
        {
            if (string.IsNullOrEmpty(resourceName) || cargoEscrow.Count == 0)
                return 0.0;

            double sum = 0.0;
            foreach (var routeEntry in cargoEscrow)
            {
                // A run never subtracts its OWN reservation - it owns what it
                // reserved (the crux of the net: only competing ships reduce the
                // amount this one sees).
                if (routeEntry.Key.BelongsTo(forRouteId, forRunId))
                    continue;
                var byPid = routeEntry.Value;
                if (byPid == null) continue;
                if (!byPid.TryGetValue(pid, out var byResource) || byResource == null)
                    continue;
                if (byResource.TryGetValue(resourceName, out double reserved) && reserved > 0.0)
                    sum += reserved;
            }
            return sum;
        }

        /// <summary>
        /// M6 escrow-hold legibility: find the COMPETING route holding the LARGEST
        /// escrow reservation on <c>(pid, resourceName)</c>, excluding
        /// <paramref name="excludeRouteId"/> (the gating route never competes with
        /// itself - the same own-route exclusion as
        /// <see cref="OtherRoutesReservedFor"/>). Deterministic tie-break: equal
        /// amounts pick the ordinal-smaller route id. Returns false when no other
        /// route holds a positive reservation there - the caller then renders the
        /// plain physical-short hold. Silent on hit and miss (mirrors
        /// <see cref="TryGetRoute"/>; the gate site logs the outcome). Pure RAM -
        /// reads only the escrow dict, never ERS/ELS.
        /// </summary>
        internal static bool TryGetReservingRoute(uint pid, string resourceName,
            string excludeRouteId, out string reservingRouteId, out double reservedAmount,
            string excludeRunId = null)
        {
            reservingRouteId = null;
            reservedAmount = 0.0;
            if (string.IsNullOrEmpty(resourceName) || cargoEscrow.Count == 0)
                return false;

            foreach (var routeEntry in cargoEscrow)
            {
                if (routeEntry.Key.BelongsTo(excludeRouteId, excludeRunId))
                    continue;
                var byPid = routeEntry.Value;
                if (byPid == null || !byPid.TryGetValue(pid, out var byResource) || byResource == null)
                    continue;
                if (!byResource.TryGetValue(resourceName, out double reserved) || !(reserved > 0.0))
                    continue;
                if (reservingRouteId == null
                    || reserved > reservedAmount
                    || (reserved == reservedAmount
                        && string.CompareOrdinal(routeEntry.Key.RouteId, reservingRouteId) < 0))
                {
                    reservingRouteId = routeEntry.Key.RouteId;
                    reservedAmount = reserved;
                }
            }
            return reservingRouteId != null;
        }

        /// <summary>
        /// The amount route <paramref name="routeId"/> has reserved on
        /// <c>(pid, resourceName)</c> (0 when absent), or one run of it when <paramref name="runId"/>
        /// names it. Pure RAM.
        /// </summary>
        internal static double ReservedByRoute(
            string routeId, uint pid, string resourceName, string runId = null)
        {
            if (string.IsNullOrEmpty(routeId) || string.IsNullOrEmpty(resourceName))
                return 0.0;
            double sum = 0.0;
            foreach (var entry in cargoEscrow)
                if (entry.Key.BelongsTo(routeId, runId)
                    && entry.Value.TryGetValue(pid, out var byResource)
                    && byResource.TryGetValue(resourceName, out double v))
                    sum += v;
            return sum;
        }

        /// <summary>
        /// Opens route <paramref name="routeId"/>'s reservation, empty until
        /// <see cref="ReserveCargo"/>: a run in flight with nothing left to reserve must not
        /// read its stops again on every tick (<see cref="HasOpenEscrow"/>).
        /// </summary>
        internal static void OpenRouteEscrow(string routeId, string runId = null)
        {
            var run = new EscrowRun(routeId, runId);
            if (!string.IsNullOrEmpty(routeId) && !cargoEscrow.ContainsKey(run))
                cargoEscrow[run] = new Dictionary<uint, Dictionary<string, double>>();
        }

        /// <summary>
        /// True from <see cref="OpenRouteEscrow"/> until the route's reservation is dropped or
        /// cleared, also while it holds nothing. The idempotency guard for the
        /// re-establish-on-resume path (M4b B3 C1): only a run whose reservation a scene switch
        /// (<c>ClearAllEscrow</c>) or a reload dropped reserves again.
        /// </summary>
        internal static bool HasOpenEscrow(string routeId, string runId = null)
        {
            return !string.IsNullOrEmpty(routeId) && EscrowRunsOf(routeId, runId) != null;
        }

        /// <summary>
        /// True when route <paramref name="routeId"/> currently holds ANY escrow
        /// reservation (any pid, any resource). Pure RAM.
        /// </summary>
        internal static bool HasEscrow(string routeId)
        {
            if (string.IsNullOrEmpty(routeId))
                return false;
            foreach (var entry in cargoEscrow)
                if (entry.Value.Count > 0 && entry.Key.BelongsTo(routeId, null))
                    return true;
            return false;
        }

        /// <summary>Test/diagnostic read: number of routes currently holding any escrow.</summary>
        internal static int EscrowRouteCountForTesting => cargoEscrow.Count;

        /// <summary>
        /// Write the current store into <paramref name="parent"/>. Strips any
        /// pre-existing <c>ROUTES</c> children first so stale entries from a
        /// prior save do not leak. When the store is empty, no <c>ROUTES</c>
        /// node is written at all — saves stay lean and
        /// <see cref="LoadRoutesFrom"/> treats a missing node as zero routes.
        /// </summary>
        internal static void SaveRoutesTo(ConfigNode parent)
        {
            if (parent == null)
            {
                ParsekLog.Warn(Tag, "SaveRoutesTo: null parent — skipped");
                return;
            }

            // Always strip pre-existing wrappers before deciding what to
            // write. A previously-saved ROUTES / dismissed-candidates node with
            // stale entries would otherwise survive an empty-store save.
            parent.RemoveNodes(RoutesParentNodeName);
            parent.RemoveNodes(DormantRoutesParentNodeName);
            parent.RemoveNodes(DismissedCandidatesNodeName);
            parent.RemoveNodes(PromptedCandidatesNodeName);
            parent.RemoveValues(StateFloorValueName);

            // The route event log and the retired route cargo stash persist with the routes
            // (todo LOGISTICS-WITHOUT-MONEY phase 2), so a load restores them exactly as
            // saved. Both are sparse: nothing is written while empty.
            RouteEventLog.SaveInto(parent);
            RetiredRouteCargoStore.SerializeInto(parent);

            // Sparse: written only while a go-back rewind's floor is alive, so every other save
            // stays byte-identical.
            if (!double.IsNaN(StateFloorUT) && !double.IsInfinity(StateFloorUT) && StateFloorUT > 0.0)
            {
                parent.AddValue(StateFloorValueName, StateFloorUT.ToString("R", CultureInfo.InvariantCulture));
                ParsekLog.Verbose(Tag,
                    "SaveRoutesTo: wrote route state floor UT " +
                    StateFloorUT.ToString("R", CultureInfo.InvariantCulture));
            }

            if (committedRoutes.Count == 0)
            {
                ParsekLog.Verbose(Tag, "SaveRoutesTo: no routes to save");
            }
            else
            {
                ConfigNode routesNode = parent.AddNode(RoutesParentNodeName);
                for (int i = 0; i < committedRoutes.Count; i++)
                {
                    Route route = committedRoutes[i];
                    if (route == null) continue;
                    ConfigNode routeNode = routesNode.AddNode(RouteChildNodeName);
                    route.SerializeInto(routeNode);
                }

                ParsekLog.Info(Tag, $"SaveRoutesTo: wrote {committedRoutes.Count} route(s)");
            }

            // Dormant routes (rewind-visibility extension): sparse sibling
            // node - written only when at least one route is dormant, so a
            // save with none stays byte-identical.
            if (dormantRoutes.Count > 0)
            {
                ConfigNode dormantNode = parent.AddNode(DormantRoutesParentNodeName);
                for (int i = 0; i < dormantRoutes.Count; i++)
                {
                    Route route = dormantRoutes[i];
                    if (route == null) continue;
                    ConfigNode routeNode = dormantNode.AddNode(RouteChildNodeName);
                    route.SerializeInto(routeNode);
                }
                ParsekLog.Info(Tag, $"SaveRoutesTo: wrote {dormantRoutes.Count} dormant route(s)");
            }

            // M6 candidate intent helper: sparse sibling node - written only
            // when at least one tree is dismissed, so saves without dismissals
            // stay byte-identical. Ids are sorted ordinal for deterministic
            // save bytes across sessions (HashSet iteration order is not).
            if (dismissedCandidateTreeIds.Count > 0)
            {
                ConfigNode dismissedNode = parent.AddNode(DismissedCandidatesNodeName);
                var ids = new List<string>(dismissedCandidateTreeIds);
                ids.Sort(StringComparer.Ordinal);
                for (int i = 0; i < ids.Count; i++)
                    dismissedNode.AddValue(DismissedTreeIdValueName, ids[i]);
                ParsekLog.Verbose(Tag,
                    $"SaveRoutesTo: wrote {ids.Count} dismissed candidate tree id(s)");
            }

            // M6 Record-Supply-Run helper: sparse sibling node, same contract
            // as the dismissed set - written only when at least one tree was
            // prompted, sorted ordinal for deterministic save bytes. An offer made but not
            // seen yet rides along (RouteRunPrompt.ResumeUnseenOffer reads it).
            string unseenOffer = RouteRunPrompt.UnseenOfferTreeId;
            if (promptedCandidateTreeIds.Count > 0 || unseenOffer != null)
            {
                ConfigNode promptedNode = parent.AddNode(PromptedCandidatesNodeName);
                var ids = new List<string>(promptedCandidateTreeIds);
                ids.Sort(StringComparer.Ordinal);
                for (int i = 0; i < ids.Count; i++)
                    promptedNode.AddValue(DismissedTreeIdValueName, ids[i]);
                if (unseenOffer != null)
                    promptedNode.AddValue(RouteRunPrompt.UnseenOfferValueName, unseenOffer);
                ParsekLog.Verbose(Tag,
                    $"SaveRoutesTo: wrote {ids.Count} prompted candidate tree id(s) " +
                    $"unseenOffer={unseenOffer ?? "<none>"}");
            }
        }

        /// <summary>
        /// The route state floor a saved <c>ParsekScenario</c> node carries
        /// (<see cref="StateFloorUT"/> as written by <see cref="SaveRoutesTo"/>); NaN when it
        /// carries none or the value does not parse.
        /// </summary>
        internal static double ReadSavedRouteStateFloorUT(ConfigNode parent)
        {
            string raw = parent?.GetValue(StateFloorValueName);
            if (string.IsNullOrEmpty(raw)
                || !double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out double ut)
                || double.IsNaN(ut) || double.IsInfinity(ut))
                return double.NaN;
            return ut;
        }

        /// <summary>
        /// <see cref="ReadSavedRouteStateFloorUT"/> over a parsed game's own
        /// <c>ParsekScenario</c> proto (the go-back rewind's parsed save); NaN without one.
        /// </summary>
        internal static double ReadSavedRouteStateFloorUTFromScenarios(IList<ProtoScenarioModule> scenarios)
        {
            if (scenarios == null)
                return double.NaN;
            for (int i = 0; i < scenarios.Count; i++)
            {
                ProtoScenarioModule proto = scenarios[i];
                if (proto != null
                    && string.Equals(proto.moduleName, nameof(ParsekScenario), StringComparison.Ordinal))
                {
                    return ReadSavedRouteStateFloorUT(proto.GetData());
                }
            }
            return double.NaN;
        }

        /// <summary>
        /// A detached copy of the route state a saved <c>ParsekScenario</c> node carries, in the
        /// shape the in-session reconcile reads it from a load's own node: the <c>ROUTES</c> and
        /// <c>ROUTE_EVENT_LOG</c> children and the route state floor. Null for a null parent. For
        /// a load whose file carries another save's routes (Discard Re-fly).
        /// </summary>
        internal static ConfigNode CopySavedRouteState(ConfigNode parent)
        {
            if (parent == null)
                return null;
            var copy = new ConfigNode(SavedRouteStateNodeName);
            ConfigNode routes = parent.GetNode(RoutesParentNodeName);
            if (routes != null)
                copy.AddNode(routes.CreateCopy());
            ConfigNode events = parent.GetNode(RouteEventLog.NodeName);
            if (events != null)
                copy.AddNode(events.CreateCopy());
            string floor = parent.GetValue(StateFloorValueName);
            if (floor != null)
                copy.AddValue(StateFloorValueName, floor);
            return copy;
        }

        /// <summary>
        /// Decodes the committed routes the <c>ROUTES</c> child of <paramref name="parent"/>
        /// carries WITHOUT touching the store: a read-only view of a loaded save's route state
        /// (the in-session load route reconcile and both rewind exits read each route's loop
        /// position as of the loaded save from it). Returns an empty list for a null parent or a
        /// save with no routes; codec rejects are dropped (the codec logs why).
        /// </summary>
        internal static List<Route> ReadSavedCommittedRoutes(ConfigNode parent)
        {
            var saved = new List<Route>();
            ConfigNode routesNode = parent?.GetNode(RoutesParentNodeName);
            if (routesNode == null)
                return saved;
            ConfigNode[] routeNodes = routesNode.GetNodes(RouteChildNodeName);
            for (int i = 0; i < routeNodes.Length; i++)
            {
                Route route = Route.DeserializeFrom(routeNodes[i]);
                if (route != null)
                    saved.Add(route);
            }
            return saved;
        }

        /// <summary>
        /// The committed routes a loaded game's own <c>ParsekScenario</c> proto carries
        /// (<see cref="ReadSavedCommittedRoutes"/> over its module node), for a load whose
        /// <c>OnLoad</c> node is not that game's: the go-back rewind parses its rewind save
        /// with <c>GamePersistence.LoadGame</c>, but the Space Center it loads reloads
        /// persistent.sfs, so OnLoad never sees the rewind save's ROUTES. Null when the list
        /// holds no <c>ParsekScenario</c> proto (the save's route state is unknown); an empty
        /// list when the save had no routes.
        /// </summary>
        internal static List<Route> ReadSavedCommittedRoutesFromScenarios(IList<ProtoScenarioModule> scenarios)
        {
            if (scenarios == null)
                return null;
            for (int i = 0; i < scenarios.Count; i++)
            {
                ProtoScenarioModule proto = scenarios[i];
                if (proto != null
                    && string.Equals(proto.moduleName, nameof(ParsekScenario), StringComparison.Ordinal))
                {
                    return ReadSavedCommittedRoutes(proto.GetData());
                }
            }
            return null;
        }

        /// <summary>
        /// Replace in-memory state with the contents of the <c>ROUTES</c>
        /// child node under <paramref name="parent"/>. Missing
        /// <c>ROUTES</c> node is the common "save with no routes" path —
        /// returns zero without warning. Routes that the Phase-2 codec
        /// rejects (null) are dropped silently here; the codec already
        /// emitted its own Warn explaining the reject reason.
        /// </summary>
        /// <returns>Number of routes successfully loaded.</returns>
        internal static int LoadRoutesFrom(ConfigNode parent)
        {
            // Wholesale replace: clear first, then fill from the save node.
            // Mirrors MilestoneStore.LoadMilestoneFile / RecordingStore load
            // semantics so callers do not have to manage the reset themselves.
            committedRoutes.Clear();
            dormantRoutes.Clear();
            dismissedCandidateTreeIds.Clear();
            promptedCandidateTreeIds.Clear();
            StateFloorUT = ReadSavedRouteStateFloorUT(parent);
            // The catch-up's session state belonged to the routes before the load; a loaded
            // route's cursors say themselves which runs are owed.
            RouteOrchestrator.ResetCatchUpSessionState("load");
            // The save's own route event log and retired route cargo replace memory's (none
            // in the node: empty), before any early return below.
            RetiredRouteCargoStore.LoadFrom(parent);
            RouteEventLog.LoadFrom(parent);
            if (!double.IsNaN(StateFloorUT))
                ParsekLog.Info(Tag,
                    "LoadRoutesFrom: route state floor UT " +
                    StateFloorUT.ToString("R", CultureInfo.InvariantCulture) + " from the save");

            if (parent == null)
            {
                ParsekLog.Verbose(Tag, "LoadRoutesFrom: null parent — 0 loaded");
                return 0;
            }

            // M6 candidate intent helper: the dismissed-candidate set is a
            // sparse SIBLING of ROUTES, so it loads before the ROUTES-node
            // check - a save with dismissals but zero routes must still
            // restore the set. Same for the prompted set (Record-Supply-Run
            // helper).
            LoadDismissedCandidatesFrom(parent);
            LoadPromptedCandidatesFrom(parent);

            ConfigNode routesNode = parent.GetNode(RoutesParentNodeName);
            if (routesNode == null)
            {
                // Dormant routes are a sparse SIBLING of ROUTES, so they load
                // even when the committed list is empty (an all-dormant save).
                LoadDormantRoutesFrom(parent);
                ParsekLog.Verbose(Tag, "LoadRoutesFrom: no ROUTES node, 0 loaded");
                return 0;
            }

            ConfigNode[] routeNodes = routesNode.GetNodes(RouteChildNodeName);
            int loaded = 0;
            int dropped = 0;
            for (int i = 0; i < routeNodes.Length; i++)
            {
                Route route = Route.DeserializeFrom(routeNodes[i]);
                if (route == null)
                {
                    // Codec already logged the Warn explaining why.
                    dropped++;
                    continue;
                }
                committedRoutes.Add(route);
                loaded++;
            }

            LoadDormantRoutesFrom(parent);

            if (dropped > 0)
            {
                ParsekLog.Info(Tag,
                    $"LoadRoutesFrom: loaded {loaded} route(s), {dropped} dropped (see prior Warn lines)");
            }
            else
            {
                ParsekLog.Info(Tag, $"LoadRoutesFrom: loaded {loaded} route(s)");
            }

            return loaded;
        }

        /// <summary>
        /// Loads the sparse <c>DORMANT_ROUTES</c> sibling node (absent = the
        /// common no-dormant path, stays quiet). Runs AFTER the committed list
        /// is populated so an entry whose id collides with a committed route
        /// is dropped (Warn, committed wins) - a shape only save-file surgery
        /// or a bug can produce, since a route lives in exactly one list.
        /// </summary>
        private static void LoadDormantRoutesFrom(ConfigNode parent)
        {
            ConfigNode dormantNode = parent.GetNode(DormantRoutesParentNodeName);
            if (dormantNode == null)
                return;

            ConfigNode[] routeNodes = dormantNode.GetNodes(RouteChildNodeName);
            int loaded = 0;
            int droppedCollision = 0;
            int droppedCodec = 0;
            var seenDormantIds = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < routeNodes.Length; i++)
            {
                Route route = Route.DeserializeFrom(routeNodes[i]);
                if (route == null)
                {
                    droppedCodec++;
                    continue;
                }
                // Dedupe against BOTH the committed list and earlier dormant
                // entries (a same-id pair only save-file surgery can produce).
                if (TryGetRoute(route.Id, out _) || !seenDormantIds.Add(route.Id))
                {
                    droppedCollision++;
                    ParsekLog.Warn(Tag,
                        $"LoadDormantRoutesFrom: dormant entry {ShortId(route.Id)} collides with a " +
                        "committed route or an earlier dormant entry - dropped (first wins)");
                    continue;
                }
                dormantRoutes.Add(route);
                loaded++;
            }
            ParsekLog.Info(Tag,
                $"LoadDormantRoutesFrom: loaded {loaded} dormant route(s)" +
                (droppedCollision > 0 ? $", {droppedCollision} collision-dropped" : string.Empty) +
                (droppedCodec > 0 ? $", {droppedCodec} codec-dropped" : string.Empty));
        }

        /// <summary>
        /// Loads the M6 dismissed-candidate tree ids from the sparse
        /// <c>DISMISSED_ROUTE_CANDIDATES</c> sibling node (absent node = the
        /// common "nothing ever dismissed" path, stays quiet), then sweeps ids
        /// whose tree was deleted / pruned since the save was written against
        /// the already-loaded committed trees.
        /// </summary>
        private static void LoadDismissedCandidatesFrom(ConfigNode parent)
        {
            ConfigNode dismissedNode = parent.GetNode(DismissedCandidatesNodeName);
            if (dismissedNode == null)
                return;

            string[] ids = dismissedNode.GetValues(DismissedTreeIdValueName);
            int added = 0;
            for (int i = 0; i < ids.Length; i++)
            {
                if (!string.IsNullOrEmpty(ids[i]) && dismissedCandidateTreeIds.Add(ids[i]))
                    added++;
            }
            ParsekLog.Verbose(Tag,
                $"LoadRoutesFrom: loaded {added} dismissed candidate tree id(s)");

            // ParsekScenario loads routes AFTER recordings/trees, so the
            // committed trees are already in memory here.
            SweepStaleDismissedCandidates(RecordingStore.CommittedTrees);
        }

        /// <summary>
        /// Loads the M6 Record-Supply-Run prompted tree ids from the sparse
        /// <c>PROMPTED_ROUTE_CANDIDATES</c> sibling node (absent node = the
        /// common "nothing ever prompted" path, stays quiet), then sweeps ids
        /// of deleted / pruned trees. Mirrors
        /// <see cref="LoadDismissedCandidatesFrom"/>.
        /// </summary>
        private static void LoadPromptedCandidatesFrom(ConfigNode parent)
        {
            ConfigNode promptedNode = parent.GetNode(PromptedCandidatesNodeName);
            if (promptedNode == null)
                return;

            string[] ids = promptedNode.GetValues(DismissedTreeIdValueName);
            int added = 0;
            for (int i = 0; i < ids.Length; i++)
            {
                if (!string.IsNullOrEmpty(ids[i]) && promptedCandidateTreeIds.Add(ids[i]))
                    added++;
            }
            ParsekLog.Verbose(Tag,
                $"LoadRoutesFrom: loaded {added} prompted candidate tree id(s)");

            SweepStalePromptedCandidates(RecordingStore.CommittedTrees);
        }

        private static string ShortId(string id)
        {
            return RouteIds.Short(id);
        }

        // -----------------------------------------------------------------
        // Phase 5: ERS-driven source-ref validation
        // -----------------------------------------------------------------

        /// <summary>
        /// The recording ids every committed AND dormant route names in its
        /// <see cref="Route.SourceRefs"/>: the recordings the source immutability contract
        /// (design 4.7) pins. <see cref="CommittedListOptimizer.RunOptimizationPass"/> leaves
        /// them unmerged, unsplit and untrimmed, because any of those rewrites moves a captured
        /// fingerprint field (id, start / end UT, sidecar epoch, proof hash) and
        /// <see cref="RevalidateSources"/> would then pause the route as SourceChanged or
        /// MissingSourceRecording, neither of which recovers by itself. Dormant routes count
        /// because they revalidate when they materialize. Never null; empty when no route
        /// carries a source ref.
        /// </summary>
        internal static HashSet<string> CollectSourceRecordingIds()
        {
            var ids = new HashSet<string>(StringComparer.Ordinal);
            AddSourceRecordingIds(committedRoutes, ids);
            AddSourceRecordingIds(dormantRoutes, ids);
            return ids;
        }

        private static void AddSourceRecordingIds(List<Route> routes, HashSet<string> ids)
        {
            for (int i = 0; i < routes.Count; i++)
            {
                Route route = routes[i];
                if (route?.SourceRefs == null) continue;
                for (int s = 0; s < route.SourceRefs.Count; s++)
                {
                    string id = route.SourceRefs[s]?.RecordingId;
                    if (!string.IsNullOrEmpty(id))
                        ids.Add(id);
                }
            }
        }

        /// <summary>
        /// True when a committed or dormant route holds a source ref for
        /// <paramref name="rec"/> that equals, field for field, the ref
        /// <see cref="RevalidateSources"/> would build from it now (so that route reads no
        /// drift on it). False for a null recording or one no route names.
        /// </summary>
        internal static bool RecordingMatchesCapturedSourceRef(Recording rec)
        {
            if (rec == null || string.IsNullOrEmpty(rec.RecordingId))
                return false;
            RouteSourceRef live = null;
            return AnySourceRefMatches(committedRoutes, rec, ref live)
                || AnySourceRefMatches(dormantRoutes, rec, ref live);
        }

        private static bool AnySourceRefMatches(List<Route> routes, Recording rec, ref RouteSourceRef live)
        {
            for (int i = 0; i < routes.Count; i++)
            {
                List<RouteSourceRef> refs = routes[i]?.SourceRefs;
                if (refs == null) continue;
                for (int s = 0; s < refs.Count; s++)
                {
                    RouteSourceRef sref = refs[s];
                    if (sref == null
                        || !string.Equals(sref.RecordingId, rec.RecordingId, StringComparison.Ordinal))
                        continue;
                    if (live == null)
                        live = BuildLiveSourceRefForComparison(rec);
                    if (FirstDifferingField(sref, live, out _))
                        return true;
                }
            }
            return false;
        }

        /// <summary>Drift token for a route whose source refs all match their live recordings.</summary>
        internal const string SourceStateNone = "none";

        /// <summary>Drift token for a route that carries no source ref.</summary>
        internal const string SourceStateNoSources = "no-sources";

        /// <summary>Per-source epoch token for a source ref whose recording is not in ERS.</summary>
        internal const string SourceEpochMissing = "missing";

        /// <summary>
        /// The read-only half of <see cref="RevalidateSources"/> for one route, for the
        /// automation route read-back: changes no status and logs nothing per route. Fills
        /// <paramref name="sourceIds"/> with each source ref's short recording id and
        /// <paramref name="sourceEpochs"/> with <c>captured/live</c>, the ref's captured
        /// sidecar epoch beside the live recording's effective epoch (the pending advance
        /// counted, as the revalidation compares it), or <c>captured/missing</c>, both in ref
        /// order. Returns the first problem the revalidation would see: <c>none</c>,
        /// <c>missing:&lt;id&gt;</c>, <c>&lt;field&gt;:&lt;id&gt;</c> (the drift field
        /// <see cref="RevalidateSources"/> names, e.g. <c>sidecar-epoch</c>), or
        /// <c>no-sources</c>.
        /// </summary>
        internal static string DescribeSourceState(
            Route route, List<string> sourceIds, List<string> sourceEpochs)
        {
            return DescribeSourceState(route, BuildErsIndex(out _, out _), sourceIds, sourceEpochs);
        }

        /// <summary>
        /// <see cref="DescribeSourceState(Route, List{string}, List{string})"/> over a given
        /// RecordingId -&gt; Recording index of the ERS. Pure.
        /// </summary>
        internal static string DescribeSourceState(
            Route route,
            Dictionary<string, Recording> ersById,
            List<string> sourceIds,
            List<string> sourceEpochs)
        {
            if (route?.SourceRefs == null || route.SourceRefs.Count == 0)
                return SourceStateNoSources;
            if (ersById == null)
                ersById = new Dictionary<string, Recording>(StringComparer.Ordinal);

            CultureInfo ic = CultureInfo.InvariantCulture;
            for (int si = 0; si < route.SourceRefs.Count; si++)
            {
                RouteSourceRef sref = route.SourceRefs[si];
                string id = sref?.RecordingId;
                sourceIds?.Add(RouteIds.Short(id));
                if (sourceEpochs == null)
                    continue;
                string captured = sref != null ? sref.SidecarEpoch.ToString(ic) : SourceEpochMissing;
                string live = !string.IsNullOrEmpty(id) && ersById.TryGetValue(id, out Recording rec) && rec != null
                    ? RouteSourceRef.EffectiveSidecarEpoch(rec.SidecarEpoch, rec.SidecarEpochAdvancePending).ToString(ic)
                    : SourceEpochMissing;
                sourceEpochs.Add(captured + "/" + live);
            }

            RouteSourceInspection inspection = InspectRouteSources(route, ersById);
            if (inspection.AnyMissing)
                return "missing:" + RouteIds.Short(inspection.FirstMissingId);
            if (inspection.AnyDrift)
                return (inspection.FirstDriftField ?? "unknown") + ":" + RouteIds.Short(inspection.FirstDriftId);
            return SourceStateNone;
        }

        /// <summary>
        /// For each committed route, validate every <see cref="RouteSourceRef"/>
        /// against the current ERS (Effective Recording Set, computed by
        /// <see cref="EffectiveState.ComputeERS"/>). Transition status to:
        /// <list type="bullet">
        ///   <item><c>MissingSourceRecording</c> if any source-ref recording id is not in ERS
        ///     (covers deletion AND supersede / rewind-retirement, since those are filtered out of ERS).</item>
        ///   <item><c>SourceChanged</c> if every source-ref recording is in ERS but at least
        ///     one fingerprint field has drifted.</item>
        ///   <item>Recovery only from <c>MissingSourceRecording</c>: if the route
        ///     was MissingSourceRecording and every source-ref now resolves AND fingerprints match,
        ///     it returns to its captured <see cref="Route.PreMissingStatus"/> (a deliberately
        ///     Paused route comes back Paused, an Active route comes back Active), defaulting to
        ///     <c>Active</c> when no baseline was captured.</item>
        /// </list>
        /// Routes in <see cref="RouteStatus.SourceChanged"/> do NOT auto-recover even when
        /// fingerprints match — design §7.4 requires explicit recreation. Routes with other
        /// non-source-related statuses (Paused, WaitingForResources, etc.) keep that status
        /// unless a source problem is detected (in which case they transition through the same
        /// rules as Active routes — a missing source is more urgent than a pause).
        /// </summary>
        /// <remarks>
        /// Called from <see cref="ParsekScenario.OnLoad"/> and from
        /// <see cref="SupersedeCommit.FlipMergeStateAndClearTransient"/> after a
        /// re-fly supersede commits the new state. New ERS-mutating code paths
        /// must add a RevalidateSources call or document why staleness is
        /// acceptable until next save/load — otherwise routes pointing at the
        /// newly-mutated recordings will retain their pre-mutation status until
        /// the next save/load cycle.
        /// </remarks>
        /// <param name="reason">Free-form audit string included in every transition log line.</param>
        /// <param name="liveEmitUT">
        /// Caller-gated timeline UT for auto-pause / auto-resume route event markers
        /// (route-timeline events). The default (-1, or any value &lt;= 0) keeps
        /// this pass SILENT - no route event is written for any flip - which is
        /// the mandatory shape for the <see cref="ParsekScenario.OnLoad"/> call
        /// sites (event-log writes during load are unsafe, and load-time status
        /// flicker would spam rows). LIVE call sites (a re-fly supersede commit
        /// via <see cref="ParsekScenario.BumpSupersedeStateVersion(double)"/>,
        /// and the dormant-materialize pass in
        /// <see cref="MaterializeDueDormantRoutes"/>) resolve the live UT
        /// defensively and pass it, so a route auto-flipping into
        /// <see cref="RouteStatus.MissingSourceRecording"/> /
        /// <see cref="RouteStatus.SourceChanged"/> stamps a
        /// <see cref="RouteEventType.RoutePaused"/> row and a recovery back to
        /// an Active-family status stamps a
        /// <see cref="RouteEventType.RouteResumed"/> row on the timeline.
        /// <see cref="RouteOrchestrator.EmitRouteLifecycleMarker"/>'s own
        /// UT &lt;= 0 guard is the second safety net.
        /// </param>
        /// <returns>The number of routes whose status changed during this pass.</returns>
        internal static int RevalidateSources(string reason, double liveEmitUT = -1.0)
        {
            string reasonOrNone = reason ?? "<none>";

            // Single ERS materialisation per pass — O(ERS size). Routes
            // iterate this dict for O(1) source-ref lookup; computing ERS
            // per source-ref would be O(routes * ERS).
            var ersById = BuildErsIndex(out int ersIndexed, out int ersTotal);

            int total = committedRoutes.Count;
            int transitioned = 0;
            // Route ids that already got a lifecycle marker THIS pass, so the
            // catch-up net below never doubles a row the flip loop just wrote.
            HashSet<string> markerEmittedThisPass = null;

            for (int ri = 0; ri < committedRoutes.Count; ri++)
            {
                Route route = committedRoutes[ri];
                if (route == null) continue;

                if (route.SourceRefs == null || route.SourceRefs.Count == 0)
                {
                    // Defensive: Phase-2 codec rejects routes with no SOURCE
                    // children, but a route already in memory (e.g. injected
                    // by a test) can land here. Log + skip; status untouched.
                    ParsekLog.Verbose(Tag,
                        $"RevalidateSources: route {ShortId(route.Id)} has no SourceRefs, skipping (reason={reasonOrNone})");
                    continue;
                }

                RouteStatus prev = route.Status;

                // Inspect every source-ref against ERS. Stop on the first
                // problem so the log line names the specific cause.
                RouteSourceInspection inspection = InspectRouteSources(route, ersById);

                RouteStatus next = DecideRevalidatedStatus(route, prev, inspection, reasonOrNone, out string cause);

                if (next != prev)
                {
                    if (IsSourceProblemStatus(next) && !IsSourceProblemStatus(prev))
                    {
                        // M4b escrow-strand fix (PR #1180 review): a route that flips into a
                        // source-problem stop state mid-cycle stops crossing and never reaches
                        // its cycle-complete escrow drop, so a stale reservation would keep
                        // mis-gating a competing route sharing that source. Idempotent no-op
                        // when nothing is held.
                        DropRouteEscrow(route.Id);
                    }

                    route.TransitionTo(next, $"{reasonOrNone}/{cause}");
                    transitioned++;

                    // Warp catch-up (plan-route-warp-catch-up.md 4.2, kind 2): a recovery to a
                    // running status keeps the anchor, and the cursors stood still while the
                    // source was missing; that time owes nothing, so they ask for a seed.
                    if (route.IsLoopRoute
                        && !RouteStatusPolicy.GhostDriving(prev)
                        && RouteStatusPolicy.GhostDriving(next))
                        RouteOrchestrator.MarkCursorSeedPending(route, "source-recovered");

                    // Route-timeline events: auto-pause / auto-resume route
                    // event markers, caller-gated on liveEmitUT (see the param doc) and
                    // emitted AFTER the transition so the route event never
                    // precedes the state it records. One row per actual flip;
                    // the no-flip path above never reaches here.
                    if (TryDecideAutoLifecycleMarker(prev, next, liveEmitUT,
                            out RouteEventType markerType, out string markerReason))
                    {
                        RouteOrchestrator.EmitRouteLifecycleMarker(
                            route, liveEmitUT, markerType, markerReason);
                        if (markerEmittedThisPass == null)
                            markerEmittedThisPass = new HashSet<string>(StringComparer.Ordinal);
                        if (!string.IsNullOrEmpty(route.Id))
                            markerEmittedThisPass.Add(route.Id);
                    }

                    // Clear the remembered baseline once we have left the missing
                    // state, so a future into-missing edge re-captures fresh and a
                    // healthy route never carries a stale pre-missing status. Reset
                    // to the Active sentinel default (the codec then omits it).
                    if (prev == RouteStatus.MissingSourceRecording
                        && next != RouteStatus.MissingSourceRecording
                        && route.PreMissingStatus != RouteStatus.Active)
                    {
                        ParsekLog.Verbose(Tag,
                            $"RevalidateSources: route {ShortId(route.Id)} clearing preMissingStatus " +
                            $"(was {route.PreMissingStatus}) after recovery to {next}");
                        route.PreMissingStatus = RouteStatus.Active;
                    }
                }
            }

            // Catch-up net (route-timeline events robustness): a LIVE pass also
            // repairs any UNMATCHED AutoPause row left behind by a silent flip
            // (a load-context revalidation, the merge-journal finisher, or any
            // future silent seam). One RouteResumed row per route whose status
            // is Active-family while its latest kept lifecycle row still says
            // paused; idempotent because the emitted row becomes the latest.
            int caughtUp = 0;
            if (liveEmitUT > 0.0)
                caughtUp = EmitCatchUpResumeMarkers(liveEmitUT, markerEmittedThisPass);

            ParsekLog.Info(Tag,
                $"RevalidateSources reason={reasonOrNone} routes={total} transitioned={transitioned} " +
                $"caughtUp={caughtUp} ersIndexed={ersIndexed} ersTotal={ersTotal}");

            return transitioned;
        }

        /// <summary>
        /// The catch-up half of the auto-pause / auto-resume marker net: on a
        /// LIVE revalidation pass, any committed route whose status is
        /// Active-family but whose LATEST kept lifecycle row
        /// (<see cref="RouteEventType.RoutePaused"/> /
        /// <see cref="RouteEventType.RouteResumed"/>, any reason, read from
        /// <see cref="RouteEventLog.StoredRows"/>, which a rewind has already
        /// retired past its cutoff) is still a RoutePaused gets a
        /// <see cref="RouteEventType.RouteResumed"/> row with
        /// <see cref="AutoResumeCatchUpReason"/>. This repairs pause history
        /// desyncs left by flips that had to run silently (load-context
        /// revalidation, the merge-journal finisher, the mid-rewind supersede
        /// rollback) - without it, the event log's latest lifecycle event
        /// keeps the route paused forever for every reader of it.
        /// Idempotent: once emitted, the resume row IS the latest lifecycle row
        /// (<see cref="RouteEventLog.Add"/> bumps the log version, so the
        /// next pass's event-log read sees it). Routes that already emitted a marker
        /// this pass are skipped (their row is authoritative and newer than the
        /// index built below). Returns the number of catch-up rows emitted.
        /// </summary>
        private static int EmitCatchUpResumeMarkers(
            double liveEmitUT, HashSet<string> markerEmittedThisPass)
        {
            if (committedRoutes.Count == 0)
                return 0;

            Dictionary<string, RouteEventType> latestByRoute =
                BuildLatestLifecycleRowIndex(RouteEventLog.StoredRows);
            if (latestByRoute.Count == 0)
                return 0;

            int emitted = 0;
            for (int i = 0; i < committedRoutes.Count; i++)
            {
                Route route = committedRoutes[i];
                if (route == null || string.IsNullOrEmpty(route.Id))
                    continue;
                if (markerEmittedThisPass != null && markerEmittedThisPass.Contains(route.Id))
                    continue;
                if (!NeedsCatchUpResume(route.Status,
                        latestByRoute.TryGetValue(route.Id, out RouteEventType latest)
                            ? latest
                            : (RouteEventType?)null))
                    continue;

                RouteOrchestrator.EmitRouteLifecycleMarker(
                    route, liveEmitUT, RouteEventType.RouteResumed, AutoResumeCatchUpReason);
                emitted++;
            }
            return emitted;
        }

        /// <summary>
        /// Pure decision for the catch-up resume row: true when the route is
        /// running (Active-family) while the route event log's latest lifecycle row
        /// still says paused. A route with NO lifecycle row (null) needs
        /// nothing; a latest RouteResumed is already consistent; a non-running
        /// status must not resume.
        /// </summary>
        internal static bool NeedsCatchUpResume(
            RouteStatus status, RouteEventType? latestLifecycleRowType)
        {
            return IsActiveFamilyStatus(status)
                && latestLifecycleRowType == RouteEventType.RoutePaused;
        }

        /// <summary>
        /// Builds a routeId -&gt; latest-lifecycle-row-type index from a
        /// route event list. Only <see cref="RouteEventType.RoutePaused"/> /
        /// <see cref="RouteEventType.RouteResumed"/> rows with a route id
        /// participate. "Latest" = highest UT, later list position winning ties
        /// (the log's stable (UT, position) order). Pure and
        /// internal for direct testing.
        /// </summary>
        internal static Dictionary<string, RouteEventType> BuildLatestLifecycleRowIndex(
            IReadOnlyList<RouteEvent> keptActions)
        {
            var latestType = new Dictionary<string, RouteEventType>(StringComparer.Ordinal);
            if (keptActions == null)
                return latestType;

            var latestUt = new Dictionary<string, double>(StringComparer.Ordinal);
            for (int i = 0; i < keptActions.Count; i++)
            {
                RouteEvent a = keptActions[i];
                if (a == null || string.IsNullOrEmpty(a.RouteId))
                    continue;
                if (a.Type != RouteEventType.RoutePaused && a.Type != RouteEventType.RouteResumed)
                    continue;
                if (latestUt.TryGetValue(a.RouteId, out double bestUt) && a.UT < bestUt)
                    continue; // an earlier row never displaces; >= keeps later list position
                latestUt[a.RouteId] = a.UT;
                latestType[a.RouteId] = a.Type;
            }
            return latestType;
        }

        /// <summary>
        /// Materialises ERS into a RecordingId -> Recording index for O(1) source-ref
        /// lookup. Returns the index and reports the indexed/total counts the caller
        /// logs with. Extracted verbatim from RevalidateSources (no logic change).
        /// </summary>
        private static Dictionary<string, Recording> BuildErsIndex(out int ersIndexed, out int ersTotal)
        {
            var ers = EffectiveState.ComputeERS();
            var ersById = new Dictionary<string, Recording>(StringComparer.Ordinal);
            ersTotal = ers != null ? ers.Count : 0;
            ersIndexed = 0;
            int ersSkippedNoId = 0;
            if (ers != null)
            {
                for (int i = 0; i < ers.Count; i++)
                {
                    var rec = ers[i];
                    if (rec == null) continue;
                    if (string.IsNullOrEmpty(rec.RecordingId))
                    {
                        ersSkippedNoId++;
                        continue;
                    }
                    // ERS contract: ids are unique among visible recordings.
                    // Use [] (overwrite) defensively in case of duplicate ids
                    // — the last entry wins, which matches CommittedRecordings
                    // append-order semantics.
                    ersById[rec.RecordingId] = rec;
                    ersIndexed++;
                }
            }
            if (ersSkippedNoId > 0)
            {
                ParsekLog.Verbose(Tag,
                    $"RevalidateSources: skipped {ersSkippedNoId} ERS entry/entries with null/empty RecordingId");
            }

            return ersById;
        }

        /// <summary>
        /// Inspects every source-ref of a route against the ERS index, stopping on the
        /// first problem so the caller's log line names the specific cause. Extracted
        /// verbatim from RevalidateSources (no logic change).
        /// </summary>
        private static RouteSourceInspection InspectRouteSources(
            Route route, Dictionary<string, Recording> ersById)
        {
            bool anyMissing = false;
            bool anyDrift = false;
            string firstMissingId = null;
            string firstDriftId = null;
            string firstDriftField = null;
            for (int si = 0; si < route.SourceRefs.Count; si++)
            {
                var sref = route.SourceRefs[si];
                if (sref == null || string.IsNullOrEmpty(sref.RecordingId))
                {
                    // A null/blank source-ref is treated as "missing" —
                    // there is no recording to validate against, so the
                    // route cannot dispatch. Same end state, distinct
                    // cause for the log.
                    anyMissing = true;
                    firstMissingId = sref?.RecordingId ?? "<null>";
                    break;
                }
                if (!ersById.TryGetValue(sref.RecordingId, out Recording rec))
                {
                    anyMissing = true;
                    firstMissingId = sref.RecordingId;
                    break;
                }
                var live = BuildLiveSourceRefForComparison(rec);
                string driftField;
                if (!FirstDifferingField(sref, live, out driftField))
                {
                    // Field-by-field comparison flagged a drift; preserve
                    // which field for the audit log line.
                    anyDrift = true;
                    firstDriftId = sref.RecordingId;
                    firstDriftField = driftField;
                    break;
                }
            }

            return new RouteSourceInspection
            {
                AnyMissing = anyMissing,
                AnyDrift = anyDrift,
                FirstMissingId = firstMissingId,
                FirstDriftId = firstDriftId,
                FirstDriftField = firstDriftField,
            };
        }

        /// <summary>
        /// Decides the next RouteStatus from a source inspection result, capturing /
        /// restoring the pre-missing baseline and emitting the audit cause string.
        /// Extracted verbatim from RevalidateSources (no logic change).
        /// </summary>
        private static RouteStatus DecideRevalidatedStatus(
            Route route,
            RouteStatus prev,
            RouteSourceInspection inspection,
            string reasonOrNone,
            out string cause)
        {
            RouteStatus next = prev;
            cause = null;

            if (inspection.AnyMissing)
            {
                next = RouteStatus.MissingSourceRecording;
                cause = $"MissingSourceRecording/source-not-in-ers id={ShortId(inspection.FirstMissingId)}";

                // Capture the pre-missing status on the INTO-missing edge only,
                // so a deliberate Paused (or any other non-source status) can be
                // restored faithfully on recovery instead of silently un-pausing
                // to Active. Guard against overwriting a previously-captured value
                // when the route is already MissingSourceRecording (a repeated
                // pass must not clobber the remembered status with the missing
                // status itself). Source-problem statuses are never captured as a
                // pre-missing baseline (they are not a state worth restoring to).
                if (prev != RouteStatus.MissingSourceRecording
                    && prev != RouteStatus.SourceChanged)
                {
                    if (route.PreMissingStatus != prev)
                    {
                        ParsekLog.Verbose(Tag,
                            $"RevalidateSources: route {ShortId(route.Id)} capturing preMissingStatus={prev} " +
                            $"(reason={reasonOrNone})");
                    }
                    route.PreMissingStatus = prev;
                }
            }
            else if (inspection.AnyDrift)
            {
                next = RouteStatus.SourceChanged;
                cause = $"SourceChanged/{inspection.FirstDriftField}-drift id={ShortId(inspection.FirstDriftId)}";
            }
            else
            {
                // No problem detected. Recovery is only allowed from
                // MissingSourceRecording — design §7.4 requires explicit
                // recreation to leave SourceChanged.
                if (prev == RouteStatus.MissingSourceRecording)
                {
                    // Restore the remembered pre-missing status so a Paused route
                    // comes back Paused and an Active route comes back Active.
                    // The default sentinel (Active) covers a route that was
                    // already MissingSourceRecording on load with no captured
                    // baseline. The production capture path never records a
                    // source-problem status as the baseline; guard against a
                    // hand-edited / corrupt save seeding SourceChanged or
                    // MissingSourceRecording (a route must never auto-recover INTO
                    // SourceChanged per design §7.4, nor loop back to Missing) by
                    // falling back to Active in those cases.
                    RouteStatus baseline = route.PreMissingStatus;
                    if (baseline == RouteStatus.SourceChanged
                        || baseline == RouteStatus.MissingSourceRecording)
                    {
                        ParsekLog.Warn(Tag,
                            $"RevalidateSources: route {ShortId(route.Id)} has an invalid " +
                            $"preMissingStatus={baseline}; falling back to Active on recovery " +
                            $"(reason={reasonOrNone})");
                        baseline = RouteStatus.Active;
                    }
                    next = baseline;
                    cause = $"{next}/source-restored preMissing={route.PreMissingStatus}";
                }
                else
                {
                    // SourceChanged stays SourceChanged. Everything else
                    // stays put — no spurious self-transitions.
                    next = prev;
                }
            }

            return next;
        }

        /// <summary>
        /// Per-route source-inspection result handed from <see cref="InspectRouteSources"/>
        /// to <see cref="DecideRevalidatedStatus"/>.
        /// </summary>
        private struct RouteSourceInspection
        {
            public bool AnyMissing;
            public bool AnyDrift;
            public string FirstMissingId;
            public string FirstDriftId;
            public string FirstDriftField;
        }

        /// <summary>
        /// True for the two source-problem stop states a loop-route can flip into
        /// during <see cref="RevalidateSources(string)"/> that halt crossing
        /// (<see cref="RouteStatus.MissingSourceRecording"/> /
        /// <see cref="RouteStatus.SourceChanged"/>). Used to gate the escrow drop
        /// so it fires only on the INTO-source-problem edge, never on a self-edge
        /// or a recovery edge.
        /// </summary>
        internal static bool IsSourceProblemStatus(RouteStatus status)
        {
            return status == RouteStatus.MissingSourceRecording
                || status == RouteStatus.SourceChanged;
        }

        // Route-timeline events: auto-pause / auto-resume marker reason tokens.
        // Stable strings (never derived from enum names) so a route event written
        // today survives any future enum rename byte-identically.
        internal const string AutoPauseMissingSourceReason = "AutoPause:MissingSourceRecording";
        internal const string AutoPauseSourceChangedReason = "AutoPause:SourceChanged";
        internal const string AutoResumeSourcesRestoredReason = "AutoResume:SourcesRestored";
        internal const string AutoResumeCatchUpReason = "AutoResume:CatchUp";

        /// <summary>
        /// True for the statuses the Logistics window's Active section holds
        /// (everything that is not the player-intent <see cref="RouteStatus.Paused"/>
        /// and not a source-problem stop state): the "route is meant to be
        /// running" family. Drives the auto-resume marker gate - a recovery
        /// that restores a deliberate Paused is NOT a resume.
        /// </summary>
        internal static bool IsActiveFamilyStatus(RouteStatus status)
        {
            return status != RouteStatus.Paused && !IsSourceProblemStatus(status);
        }

        /// <summary>
        /// Pure decision for the auto-pause / auto-resume route event markers a
        /// LIVE <see cref="RevalidateSources(string, double)"/> pass emits
        /// (route-timeline events). Returns true with the marker type + reason
        /// when a row must be written; false keeps the flip silent.
        /// <list type="bullet">
        ///   <item><paramref name="liveEmitUT"/> &lt;= 0: never emit (the
        ///     OnLoad-silent gate; load passes leave the route event log untouched).</item>
        ///   <item>No flip (<paramref name="prev"/> == <paramref name="next"/>):
        ///     never emit (defensive; the caller only invokes on a flip).</item>
        ///   <item>INTO a source-problem state from a non-source-problem state:
        ///     <see cref="RouteEventType.RoutePaused"/> with
        ///     <see cref="AutoPauseMissingSourceReason"/> /
        ///     <see cref="AutoPauseSourceChangedReason"/>. A Missing &lt;-&gt;
        ///     SourceChanged shuffle emits nothing (already auto-paused).</item>
        ///   <item>Recovery from <see cref="RouteStatus.MissingSourceRecording"/>
        ///     to an Active-family status:
        ///     <see cref="RouteEventType.RouteResumed"/> with
        ///     <see cref="AutoResumeSourcesRestoredReason"/>. A recovery that
        ///     restores <see cref="RouteStatus.Paused"/> emits nothing - the
        ///     route was deliberately paused before its sources vanished, so
        ///     nothing resumed.</item>
        /// </list>
        /// </summary>
        internal static bool TryDecideAutoLifecycleMarker(
            RouteStatus prev, RouteStatus next, double liveEmitUT,
            out RouteEventType type, out string reason)
        {
            type = default;
            reason = null;

            if (liveEmitUT <= 0.0)
                return false; // OnLoad-silent gate: load passes never write rows.
            if (prev == next)
                return false; // no flip, no row (defensive).

            if (IsSourceProblemStatus(next) && !IsSourceProblemStatus(prev))
            {
                type = RouteEventType.RoutePaused;
                reason = next == RouteStatus.MissingSourceRecording
                    ? AutoPauseMissingSourceReason
                    : AutoPauseSourceChangedReason;
                return true;
            }

            if (prev == RouteStatus.MissingSourceRecording && IsActiveFamilyStatus(next))
            {
                type = RouteEventType.RouteResumed;
                reason = AutoResumeSourcesRestoredReason;
                return true;
            }

            return false;
        }

        // Builds a comparison-only RouteSourceRef from a live Recording so
        // RevalidateSources can compare field-by-field. Mirrors the Phase-1
        // capture shape; the only computed field is RouteProofHash.
        private static RouteSourceRef BuildLiveSourceRefForComparison(Recording rec)
        {
            if (rec == null)
            {
                return new RouteSourceRef
                {
                    RouteProofHash = RouteProofHasher.NoRouteProofSentinel
                };
            }
            return new RouteSourceRef
            {
                RecordingId = rec.RecordingId,
                TreeId = rec.TreeId,
                TreeOrder = rec.TreeOrder,
                RecordingFormatVersion = rec.RecordingFormatVersion,
                RecordingSchemaGeneration = rec.RecordingSchemaGeneration,
                SidecarEpoch = RouteSourceRef.EffectiveSidecarEpoch(
                    rec.SidecarEpoch, rec.SidecarEpochAdvancePending),
                StartUT = rec.StartUT,
                EndUT = rec.EndUT,
                RouteProofHash = RouteProofHasher.ComputeRouteProofHashFromRecording(rec)
            };
        }

        /// <summary>
        /// Compares two source-refs field by field and returns true when every
        /// field matches. On mismatch, <paramref name="differingField"/> names
        /// the first differing field (in declaration order) so the audit log
        /// can pinpoint the drift.
        /// </summary>
        private static bool FirstDifferingField(
            RouteSourceRef a, RouteSourceRef b, out string differingField)
        {
            differingField = null;
            if (a == null && b == null) return true;
            if (a == null || b == null)
            {
                differingField = "ref-null";
                return false;
            }

            if (!string.Equals(a.RecordingId, b.RecordingId, StringComparison.Ordinal))
            { differingField = "recording-id"; return false; }
            if (!string.Equals(a.TreeId, b.TreeId, StringComparison.Ordinal))
            { differingField = "tree-id"; return false; }
            if (a.TreeOrder != b.TreeOrder)
            { differingField = "tree-order"; return false; }
            if (a.RecordingFormatVersion != b.RecordingFormatVersion)
            { differingField = "recording-format-version"; return false; }
            if (a.RecordingSchemaGeneration != b.RecordingSchemaGeneration)
            { differingField = "recording-schema-generation"; return false; }
            if (a.SidecarEpoch != b.SidecarEpoch)
            { differingField = "sidecar-epoch"; return false; }
            if (!a.StartUT.Equals(b.StartUT))
            { differingField = "start-ut"; return false; }
            if (!a.EndUT.Equals(b.EndUT))
            { differingField = "end-ut"; return false; }
            if (!string.Equals(a.RouteProofHash, b.RouteProofHash, StringComparison.Ordinal))
            { differingField = "route-proof-hash"; return false; }
            return true;
        }
    }
}

