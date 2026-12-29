using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek.Logistics
{
    /// <summary>
    /// Timeline-derived pause state for a kept route at a rewind cutoff,
    /// computed by <see cref="RouteRewindClassifier.DeriveTimelineStatus"/>
    /// from the KEPT (post-Rec-1-retire) <see cref="RouteEventType.RoutePaused"/>
    /// / <see cref="RouteEventType.RouteResumed"/> route events.
    /// </summary>
    internal enum RouteTimelineStatus
    {
        /// <summary>No kept pause/resume marker for the route: it predates the
        /// route-timeline-events feature or was never paused. Leave the live
        /// status alone.</summary>
        NoMarker = 0,

        /// <summary>The latest kept marker at/before the cutoff is
        /// <see cref="RouteEventType.RoutePaused"/>.</summary>
        Paused = 1,

        /// <summary>The latest kept marker at/before the cutoff is
        /// <see cref="RouteEventType.RouteResumed"/>.</summary>
        Active = 2,
    }

    /// <summary>
    /// Pure, Unity-free helpers for the route rewind-visibility extension
    /// (dormant routes; plan
    /// <c>docs/dev/done/plans/plan-route-rewind-dormant-visibility.md</c>).
    ///
    /// <para><b>The model.</b> RouteStore is preserved in memory across every
    /// in-session load (LoadRoutesFrom runs only on the cold-start branch), so
    /// a Rewind-to-Separation must move-and-replace the route lists itself:
    /// routes created AFTER the rewind cutoff become DORMANT (invisible,
    /// non-firing, preserved definition) and re-materialize when the re-flown
    /// timeline passes their <see cref="Route.CreatedUT"/> again; routes
    /// created BEFORE the cutoff stay committed but get their forward-looking
    /// cycle state reconciled so the loop clock does not silently swallow
    /// re-flown cycles against abandoned-future cursors.</para>
    ///
    /// <para>All classification/reconcile methods are pure with respect to
    /// statics (they mutate only the Route instances handed in) so xUnit
    /// drives them directly. The ONE orchestration entry point that touches
    /// statics is <see cref="RouteRewindClassifier.ReconcileStoreAtRewind"/>
    /// (RouteStore escrow drop + install), shared by BOTH rewind exits:
    /// the Re-Fly seam (<c>ReconciliationBundle.Restore(cutoff)</c>) and the
    /// go-back seam (<c>ParsekScenario.HandleRewindOnLoad</c>). Dormant
    /// drain lives in <c>RouteStore.MaterializeDueDormantRoutes</c>.</para>
    /// </summary>
    internal static class RouteRewindClassifier
    {
        private const string Tag = "Route";
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;

        /// <summary>
        /// Splits the captured route lists at a rewind cutoff. Captured
        /// committed routes with <see cref="Route.CreatedUT"/> strictly after
        /// <paramref name="cutoffUT"/> move to the dormant list; routes created
        /// at/before the cutoff, or with an UNKNOWN creation stamp
        /// (<c>CreatedUT &lt; 0</c>, legacy), stay committed. Captured dormant
        /// entries are carried forward (they are still future) and deduped by
        /// id against the committed result and among themselves (first wins).
        /// A committed route whose id is in <paramref name="forceDormantRouteIds"/>
        /// goes dormant too: a load of a save written inside a go-back's window
        /// sends the routes created after that save dormant although their
        /// <see cref="Route.CreatedUT"/> is not after the floor-raised cutoff
        /// (<c>RouteLoadReconcile.SelectRoutesCreatedAfterTheSave</c>).
        /// Null entries and null lists are tolerated.
        /// </summary>
        internal static void Classify(
            IReadOnlyList<Route> capturedCommitted,
            IReadOnlyList<Route> capturedDormant,
            double cutoffUT,
            out List<Route> committed,
            out List<Route> dormant,
            ICollection<string> forceDormantRouteIds = null)
        {
            committed = new List<Route>();
            dormant = new List<Route>();
            var seen = new HashSet<string>(StringComparer.Ordinal);

            if (capturedCommitted != null)
            {
                for (int i = 0; i < capturedCommitted.Count; i++)
                {
                    Route r = capturedCommitted[i];
                    if (r == null || string.IsNullOrEmpty(r.Id) || !seen.Add(r.Id))
                        continue;
                    if ((r.CreatedUT >= 0.0 && r.CreatedUT > cutoffUT)
                        || (forceDormantRouteIds != null && forceDormantRouteIds.Contains(r.Id)))
                        dormant.Add(r);
                    else
                        committed.Add(r);
                }
            }

            if (capturedDormant != null)
            {
                for (int i = 0; i < capturedDormant.Count; i++)
                {
                    Route r = capturedDormant[i];
                    if (r == null || string.IsNullOrEmpty(r.Id) || !seen.Add(r.Id))
                        continue;
                    dormant.Add(r);
                }
            }
        }

        /// <summary>
        /// Reconciles a KEPT (pre-cutoff-created) committed route's
        /// forward-looking cycle state after a rewind, fixing the stale-cursor
        /// bug (plan section 1): without this, the loop-clock crossing detector
        /// compares against abandoned-future observations and silently swallows
        /// re-flown cycles whose Rec-1-retired route events then never re-emit.
        ///
        /// <para>Resets the loop cursors unconditionally (mirrors the
        /// <c>TryActivate</c> reset discipline: -1 means the first post-rewind
        /// crossing fires). The reset alone is NOT safe against a double fire:
        /// the dispatch dedup keys on the counter-based cycle id, not the loop
        /// index, so the crossing that most recently passed before the cutoff
        /// would fire again under a fresh id. Each production caller of
        /// <see cref="ReconcileStoreAtRewind"/> therefore restores the loop
        /// position from the loaded save's own route copy afterwards
        /// (<c>RouteLoadReconcile.RestoreLoopPositionFromSave</c>); the reset is
        /// what stands for a route the save does not carry or whose clock
        /// definition changed. Clears in-flight cycle state whose UTs lie beyond the
        /// cutoff (an InTransit cycle started after the cutoff returns to
        /// Active), and holds / partial reports stamped after the cutoff.
        /// <see cref="Route.CompletedCycles"/> / <see cref="Route.SkippedCycles"/>
        /// are NOT touched here: the rewind seam reconstructs them from the
        /// kept route events via <see cref="ReconstructCycleCounters"/> right
        /// after this reconcile, and the loop-position restore then puts the
        /// save's own counters back with the cursors.</para>
        /// </summary>
        /// <returns>True when anything changed (for batch counting).</returns>
        internal static bool ResetCycleStateForRewind(Route route, double cutoffUT)
        {
            if (route == null)
                return false;

            bool changed = false;

            if (route.LastObservedLoopCycleIndex != -1)
            {
                route.LastObservedLoopCycleIndex = -1;
                changed = true;
            }
            if (route.WindowAnchorCycleIndex != -1)
            {
                route.WindowAnchorCycleIndex = -1;
                changed = true;
            }
            changed |= RouteOrchestrator.ResetStopFireStateReturningChanged(route);
            // The reset cursors count no clock (W1 landings PR M); the save's restore puts the
            // save's own clock back with its cursors. Not counted: it follows the cursors.
            route.ClearBackingClock();
            route.SettleOnTodaysTiming();
            // For a route the loaded save does not carry; the restore sets the save's own date.
            if (route.LoopRules107FromUT > cutoffUT && route.LoopRules107FromUT > route.LoopAnchorUT)
                route.LoopRules107FromUT = Math.Max(cutoffUT, route.LoopAnchorUT);
            route.ShipsFromUT = double.NaN;
            route.OpenRuns = null;
            route.DroppedRunIds = null;
            route.ClearLadderBase();
            route.ClearLaunchChecks();
            // Warp catch-up (plan-route-warp-catch-up.md 4.2, kind 2): the reset keeps the
            // anchor (the caller's restore puts the save's back), so the reset cursors ask for a
            // seed. RouteLoadReconcile.RestoreLoopPositionFromSave replaces the flag with the
            // save's own when it restores the save's cursors; a route it does not restore keeps
            // it. Not counted in the return: it is a request, not reconciled state.
            if (route.IsLoopRoute)
                RouteOrchestrator.MarkCursorSeedPending(route, "rewind-reset");

            // In-flight cycle state referencing the abandoned future.
            if (route.CurrentCycleStartUT.HasValue && route.CurrentCycleStartUT.Value > cutoffUT)
            {
                route.CurrentCycleStartUT = null;
                route.PendingDeliveryUT = null;
                route.PendingStopIndex = -1;
                route.CurrentSegmentIndex = -1;
                if (route.Status == RouteStatus.InTransit)
                    route.TransitionTo(RouteStatus.Active, "rewind-cycle-reconcile");
                changed = true;
            }
            if (route.PendingDeliveryUT.HasValue && route.PendingDeliveryUT.Value > cutoffUT)
            {
                route.PendingDeliveryUT = null;
                route.PendingStopIndex = -1;
                changed = true;
            }
            if (route.NextEligibilityCheckUT.HasValue && route.NextEligibilityCheckUT.Value > cutoffUT)
            {
                route.NextEligibilityCheckUT = null;
                changed = true;
            }
            // Legacy (non-loop) dispatch path: an abandoned-future NextDispatchUT
            // would Skip("not-due-yet") every re-flown cycle until the abandoned
            // UT - the same stall the cursor reset fixes for loop routes. Pull it
            // back to the cutoff (due promptly); v0 loop routes never read it.
            if (route.NextDispatchUT > cutoffUT)
            {
                route.NextDispatchUT = cutoffUT;
                changed = true;
            }

            // Holds / partial reports stamped in the abandoned future.
            if (route.LastHoldUT > cutoffUT)
            {
                route.ClearHold("rewind-cycle-reconcile");
                changed = true;
            }
            if (route.LastPartialDeliveryUT > cutoffUT)
            {
                route.LastPartialDeliverySummary = null;
                route.LastPartialDeliveryUT = -1.0;
                route.LastPartialDeliveryCycleId = null;
                changed = true;
            }

            if (changed)
            {
                ParsekLog.Verbose(Tag,
                    $"RewindReconcile: route {RouteIds.Short(route.Id)} cycle state reset " +
                    $"at cutoff={cutoffUT.ToString("R", IC)} status={route.Status}");
            }
            return changed;
        }

        /// <summary>
        /// Reason prefix stamped on AUTO-emitted <see cref="RouteEventType.RoutePaused"/>
        /// rows (source-validity flips in <c>RouteStore.RevalidateSources</c>;
        /// the emitters live in the dormant-UI slice - the PREFIX string, not
        /// their code, is the stable contract). Auto rows describe source
        /// VALIDITY, not player intent, and are ignored by
        /// <see cref="DeriveTimelineStatus"/>.
        /// </summary>
        private const string AutoPauseReasonPrefix = "AutoPause:";

        /// <summary>Auto-resume counterpart of <see cref="AutoPauseReasonPrefix"/>
        /// (e.g. <c>AutoResume:SourcesRestored</c> / <c>AutoResume:CatchUp</c>).</summary>
        private const string AutoResumeReasonPrefix = "AutoResume:";

        /// <summary>
        /// True for an AUTO lifecycle marker (reason starts with
        /// <see cref="AutoPauseReasonPrefix"/> / <see cref="AutoResumeReasonPrefix"/>,
        /// ordinal). A null/empty reason is treated as PLAYER intent for
        /// backward compatibility with legacy rows.
        /// </summary>
        internal static bool IsAutoLifecycleRow(RouteEvent a)
        {
            string reason = a.RouteEndpointReason;
            if (string.IsNullOrEmpty(reason))
                return false;
            return reason.StartsWith(AutoPauseReasonPrefix, StringComparison.Ordinal)
                || reason.StartsWith(AutoResumeReasonPrefix, StringComparison.Ordinal);
        }

        /// <summary>
        /// Derives a KEPT route's timeline-correct pause state at a rewind
        /// cutoff from the KEPT route events (route-timeline events). It stands only for a
        /// route the loaded save does not hold: every other kept route then takes its status
        /// from the save's own copy (<c>RouteLoadReconcile.RestorePlayerStateFromSave</c>). The LATEST
        /// PLAYER-DRIVEN <see cref="RouteEventType.RoutePaused"/> /
        /// <see cref="RouteEventType.RouteResumed"/> row for
        /// <paramref name="routeId"/> wins.
        ///
        /// <para><b>Auto rows are skipped entirely:</b> rows whose reason
        /// starts with <c>AutoPause:</c> / <c>AutoResume:</c> (emitted by the
        /// source-validity flips in <c>RevalidateSources</c>) describe source
        /// VALIDITY, which re-derives from ERS via RevalidateSources after
        /// every rewind - replaying them as player intent would pause a route
        /// the player never paused (and poison the
        /// <see cref="Route.PreMissingStatus"/> recovery baseline). Only
        /// player-driven rows (<c>player-pause</c>, <c>player-activate</c>,
        /// <c>delivered-then-paused</c>, <c>delivered-partial-then-paused</c>,
        /// <c>delivered-replay-then-paused</c>, <c>blocked-then-paused</c>, or a
        /// legacy null/empty reason)
        /// carry intent, so the latest PLAYER row wins regardless of newer
        /// auto rows.</para> <paramref name="keptActions"/> is
        /// the post-Rec-1-retire list, so every route-typed row in it already
        /// satisfies UT &lt;= cutoff — no cutoff parameter is needed. Ordering:
        /// higher UT wins; ties at the same UT resolve by higher
        /// <see cref="RouteEvent.Sequence"/> (a RouteResumed and a RoutePaused
        /// at identical UT+Sequence are not producible by the emitters; list
        /// order breaks that degenerate tie). Returns
        /// <see cref="RouteTimelineStatus.NoMarker"/> when the route has no
        /// kept marker (predates the feature, or was never paused/resumed).
        ///
        /// <para><b>Resume-needs-a-recorded-pause gate:</b> a derived Active
        /// verdict is only returned when at least one kept PLAYER-DRIVEN
        /// <see cref="RouteEventType.RoutePaused"/> row exists for the route
        /// (a resume must resume something recorded; auto pause rows do not
        /// satisfy the gate because they are skipped from the scan). Otherwise the resume
        /// row proves the route WAS paused at some marker-less point (a
        /// pre-feature pause, or one whose emission was skipped on an
        /// unresolved UT), and un-pausing on its evidence alone could undo a
        /// pause the timeline never recorded; the verdict downgrades to
        /// NoMarker (status left alone). Remaining degenerate case
        /// (accepted): a kept RoutePaused from an EARLIER pause cycle followed
        /// by a kept resume followed by a marker-less LATER pause still
        /// derives Active - the marker-less pause is unrecoverable by
        /// construction, and the kept rows genuinely end in a resume.</para>
        /// Pure: null lists / null entries tolerated.
        /// </summary>
        internal static RouteTimelineStatus DeriveTimelineStatus(
            string routeId, IReadOnlyList<RouteEvent> keptActions)
        {
            if (string.IsNullOrEmpty(routeId) || keptActions == null)
                return RouteTimelineStatus.NoMarker;

            bool found = false;
            bool anyPausedRow = false;
            double bestUT = double.NegativeInfinity;
            int bestSeq = int.MinValue;
            RouteTimelineStatus best = RouteTimelineStatus.NoMarker;

            for (int i = 0; i < keptActions.Count; i++)
            {
                RouteEvent a = keptActions[i];
                if (a == null || !string.Equals(a.RouteId, routeId, StringComparison.Ordinal))
                    continue;
                if (a.Type != RouteEventType.RoutePaused && a.Type != RouteEventType.RouteResumed)
                    continue;
                // Auto lifecycle rows (source-validity flips) carry no player
                // intent: skip them BEFORE the pause-row gate and the
                // latest-marker scan, so the latest PLAYER row wins.
                if (IsAutoLifecycleRow(a))
                    continue;
                if (a.Type == RouteEventType.RoutePaused)
                    anyPausedRow = true;
                if (found && (a.UT < bestUT || (a.UT == bestUT && a.Sequence < bestSeq)))
                    continue;
                found = true;
                bestUT = a.UT;
                bestSeq = a.Sequence;
                best = a.Type == RouteEventType.RoutePaused
                    ? RouteTimelineStatus.Paused
                    : RouteTimelineStatus.Active;
            }

            if (best == RouteTimelineStatus.Active && !anyPausedRow)
                return RouteTimelineStatus.NoMarker;
            return best;
        }

        /// <summary>
        /// Applies a <see cref="DeriveTimelineStatus"/> verdict to a KEPT
        /// route at the rewind seam. Rules:
        /// derived <see cref="RouteTimelineStatus.Paused"/> flips only the
        /// ghost-driving / wait statuses (<see cref="RouteStatus.Active"/>,
        /// <see cref="RouteStatus.WaitingForResources"/>,
        /// <see cref="RouteStatus.DestinationFull"/>) to Paused; derived
        /// <see cref="RouteTimelineStatus.Active"/> flips only a
        /// <see cref="RouteStatus.Paused"/> route back to Active;
        /// <see cref="RouteTimelineStatus.NoMarker"/> leaves the status alone.
        /// <see cref="RouteStatus.InTransit"/> is owned by
        /// <see cref="ResetCycleStateForRewind"/> (a pre-cutoff in-flight cycle
        /// is real and must complete).
        ///
        /// <para><b>Validity statuses:</b> a route sitting in
        /// <see cref="RouteStatus.MissingSourceRecording"/> /
        /// <see cref="RouteStatus.SourceChanged"/> /
        /// <see cref="RouteStatus.EndpointLost"/> keeps that LIVE status
        /// (validity re-derives from the world elsewhere), but the derived
        /// verdict is written to <see cref="Route.PreMissingStatus"/> instead,
        /// so a later recovery (RevalidateSources restores the pre-missing
        /// baseline) lands on the timeline-correct Paused/Active state rather
        /// than the pre-rewind captured one.</para>
        /// Returns true when the status or the pre-missing baseline changed.
        /// </summary>
        internal static bool ApplyDerivedTimelineStatus(Route route, RouteTimelineStatus derived)
        {
            if (route == null || derived == RouteTimelineStatus.NoMarker)
                return false;

            bool validityStatus =
                route.Status == RouteStatus.MissingSourceRecording
                || route.Status == RouteStatus.SourceChanged
                || route.Status == RouteStatus.EndpointLost;
            if (validityStatus)
            {
                RouteStatus baseline = derived == RouteTimelineStatus.Paused
                    ? RouteStatus.Paused
                    : RouteStatus.Active;
                if (route.PreMissingStatus == baseline)
                    return false;
                ParsekLog.Info(Tag,
                    $"RewindReconcile: route {RouteIds.Short(route.Id)} status={route.Status} kept; " +
                    $"preMissingStatus {route.PreMissingStatus}->{baseline} " +
                    "reason=rewind-status-derivation (recovery restores the timeline-correct state)");
                route.PreMissingStatus = baseline;
                return true;
            }

            if (derived == RouteTimelineStatus.Paused)
            {
                bool ghostDrivingOrWait =
                    route.Status == RouteStatus.Active
                    || route.Status == RouteStatus.WaitingForResources
                    || route.Status == RouteStatus.DestinationFull;
                if (!ghostDrivingOrWait)
                    return false;
                route.TransitionTo(RouteStatus.Paused, "rewind-status-derivation");
                return true;
            }

            // derived == Active: only un-pause an explicitly Paused route.
            if (route.Status != RouteStatus.Paused)
                return false;
            route.TransitionTo(RouteStatus.Active, "rewind-status-derivation");
            return true;
        }

        /// <summary>
        /// Unconditionally clears the armed one-shot flags
        /// (<see cref="Route.PauseAfterCurrentCycle"/>,
        /// <see cref="Route.SendOnceArmed"/>) on a KEPT route at rewind.
        /// A route the loaded save holds takes the save's own flags back afterwards
        /// (<c>RouteLoadReconcile.RestorePlayerStateFromSave</c>); for any other
        /// route an armed one-shot does not survive time travel: the flags carry no
        /// timestamp, so there is no way to tell whether the arm happened
        /// before or after the cutoff — and an arm that survived a rewind
        /// would pause (or stamp Send Once provenance on) a re-flown cycle
        /// the player never armed on the surviving timeline. Dropping a
        /// pre-cutoff arm is the safe direction: the player can trivially
        /// re-arm, while a phantom pause/one-shot cannot be traced.
        /// Returns true when either flag was set.
        /// </summary>
        internal static bool ClearArmedOneShotFlags(Route route)
        {
            if (route == null)
                return false;
            bool changed = route.PauseAfterCurrentCycle || route.SendOnceArmed;
            route.PauseAfterCurrentCycle = false;
            route.SendOnceArmed = false;
            if (changed)
            {
                ParsekLog.Verbose(Tag,
                    $"RewindReconcile: route {RouteIds.Short(route.Id)} cleared armed one-shot " +
                    "flags (PauseAfterCurrentCycle/SendOnceArmed do not survive time travel)");
            }
            return changed;
        }

        /// <summary>
        /// Parses the cycle ordinal from a <c>cycle-N</c> style
        /// <see cref="RouteEvent.RouteCycleId"/>: the numeric suffix after the
        /// LAST '-'. Returns false for null/empty ids, ids without a dash, or
        /// non-numeric suffixes (unparseable ids are ignored by
        /// <see cref="ReconstructCycleCounters"/>).
        /// </summary>
        internal static bool TryParseCycleOrdinal(string cycleId, out int ordinal)
        {
            ordinal = -1;
            if (string.IsNullOrEmpty(cycleId))
                return false;
            int dash = cycleId.LastIndexOf('-');
            if (dash < 0 || dash == cycleId.Length - 1)
                return false;
            return int.TryParse(
                cycleId.Substring(dash + 1),
                System.Globalization.NumberStyles.None, IC, out ordinal);
        }

        /// <summary>
        /// Best-effort reconstruction of a KEPT route's cycle counters from the
        /// kept route events at the rewind seam (fixes the documented cosmetic
        /// counter-inflation residual). It stands only for a route the loaded
        /// save does not carry or whose clock changed after it: every other kept
        /// route takes the save's own counters back with its loop cursors
        /// (<c>RouteLoadReconcile.RestoreCycleCountersFromSave</c>), because this
        /// rebuild counts a part-delivered loop multi-stop cycle as completed
        /// (a loop route sets no in-flight cycle start). Let <c>maxOrdinal</c> be the highest
        /// ordinal parsed from the route's kept
        /// <see cref="RouteEventType.RouteDispatched"/> rows' cycle ids
        /// (unparseable ids ignored). If NO kept dispatch rows exist, both
        /// counters reset to 0. Otherwise the target depends on whether the
        /// route retained a KEPT IN-FLIGHT cycle
        /// (<see cref="Route.CurrentCycleStartUT"/> still set - MUST be
        /// evaluated AFTER <see cref="ResetCycleStateForRewind"/>, which nulls
        /// a post-cutoff cycle start; the rewind seam guarantees that order):
        ///
        /// <para><b>Kept in-flight cycle (the straddle case):</b> the in-flight
        /// cycle is the LATEST kept dispatch (ordinal <c>maxOrdinal</c>) and
        /// its identity must survive: the delivery-time recompute is
        /// <c>cycle-{Completed + Skipped}</c>, so the sum must land ON
        /// <c>maxOrdinal</c> or a straddling multi-stop cycle re-fires its
        /// already-delivered window under a NEW id, misses the kept row in the
        /// per-window event-log dedup, and double-delivers cargo.
        /// <see cref="Route.CompletedCycles"/> = distinct delivered kept cycle
        /// ids EXCLUDING the in-flight cycle's own id (its kept delivered rows
        /// are earlier windows of an incomplete cycle, not a completed one);
        /// <see cref="Route.SkippedCycles"/> = <c>maxOrdinal - Completed</c>
        /// clamped to &gt;= 0. Uniqueness holds: the sum equals the in-flight
        /// cycle's own ordinal, and the NEXT id is only minted after that
        /// cycle completes and bumps the sum past <c>maxOrdinal</c>.</para>
        ///
        /// <para><b>No kept in-flight cycle:</b>
        /// <see cref="Route.CompletedCycles"/> = distinct delivered kept cycle
        /// ids, <see cref="Route.SkippedCycles"/> =
        /// <c>(maxOrdinal + 1) - Completed</c> clamped to &gt;= 0. A cycle
        /// dispatched but not delivered at the cutoff counts as SKIPPED (its
        /// delivery re-runs live under a fresh id) - cosmetically imprecise
        /// but safe: <c>Completed + max(0, maxOrdinal + 1 - Completed) &gt;=
        /// maxOrdinal + 1 &gt; maxOrdinal</c>, so the next live dispatch can
        /// never re-use a kept row's cycle id.</para>
        /// Returns true when either counter changed.
        /// </summary>
        internal static bool ReconstructCycleCounters(
            Route route, IReadOnlyList<RouteEvent> keptActions)
        {
            if (route == null)
                return false;

            bool anyDispatchRows = false;
            int maxOrdinal = -1;
            string maxOrdinalCycleId = null;
            HashSet<string> deliveredCycleIds = null;

            if (keptActions != null)
            {
                for (int i = 0; i < keptActions.Count; i++)
                {
                    RouteEvent a = keptActions[i];
                    if (a == null || !string.Equals(a.RouteId, route.Id, StringComparison.Ordinal))
                        continue;
                    if (a.Type == RouteEventType.RouteDispatched)
                    {
                        anyDispatchRows = true;
                        if (TryParseCycleOrdinal(a.RouteCycleId, out int ord) && ord > maxOrdinal)
                        {
                            maxOrdinal = ord;
                            maxOrdinalCycleId = a.RouteCycleId;
                        }
                    }
                    else if (a.Type == RouteEventType.RouteCargoDelivered
                        && !string.IsNullOrEmpty(a.RouteCycleId))
                    {
                        if (deliveredCycleIds == null)
                            deliveredCycleIds = new HashSet<string>(StringComparer.Ordinal);
                        deliveredCycleIds.Add(a.RouteCycleId);
                    }
                }
            }

            bool keptInFlightCycle = route.CurrentCycleStartUT.HasValue;
            int completed = 0;
            int skipped = 0;
            if (anyDispatchRows)
            {
                completed = deliveredCycleIds != null ? deliveredCycleIds.Count : 0;
                if (keptInFlightCycle)
                {
                    // The kept in-flight cycle is not completed; its kept
                    // delivered rows (earlier windows of a straddling
                    // multi-stop cycle) must not count, and the sum must land
                    // ON its ordinal so the delivery-time cycleId recompute
                    // reproduces the dispatch's id (see XML doc above).
                    if (maxOrdinalCycleId != null && deliveredCycleIds != null
                        && deliveredCycleIds.Contains(maxOrdinalCycleId))
                        completed--;
                    skipped = maxOrdinal - completed;
                }
                else
                {
                    skipped = (maxOrdinal + 1) - completed;
                }
                if (skipped < 0)
                    skipped = 0;
            }

            bool changed = route.CompletedCycles != completed || route.SkippedCycles != skipped;
            if (changed)
            {
                ParsekLog.Verbose(Tag,
                    $"RewindReconcile: route {RouteIds.Short(route.Id)} counters reconstructed " +
                    $"completed {route.CompletedCycles.ToString(IC)}->{completed.ToString(IC)} " +
                    $"skipped {route.SkippedCycles.ToString(IC)}->{skipped.ToString(IC)} " +
                    $"maxKeptDispatchOrdinal={maxOrdinal.ToString(IC)} " +
                    $"keptInFlightCycle={(keptInFlightCycle ? "1" : "0")}");
                route.CompletedCycles = completed;
                route.SkippedCycles = skipped;
            }
            return changed;
        }

        // One walk over the kept rows for all routes: a long warp's folded runs are built row by
        // row as they are read, so a walk per route would build them all again for each.
        private static Dictionary<string, List<RouteEvent>> GroupByRoute(IReadOnlyList<RouteEvent> rows)
        {
            var byRoute = new Dictionary<string, List<RouteEvent>>(StringComparer.Ordinal);
            if (rows == null)
                return byRoute;
            foreach (RouteEvent e in rows)
            {
                if (e?.RouteId == null)
                    continue;
                if (!byRoute.TryGetValue(e.RouteId, out List<RouteEvent> own))
                    byRoute[e.RouteId] = own = new List<RouteEvent>();
                own.Add(e);
            }
            return byRoute;
        }

        /// <summary>
        /// True when a dormant route's creation point has been reached by the
        /// (re-flown) timeline: <c>currentUT &gt;= CreatedUT</c>. A route with
        /// an unknown stamp (<c>&lt; 0</c>) can never be dormant by
        /// <see cref="Classify"/>, but is treated as due defensively so it can
        /// never be stranded invisible.
        /// </summary>
        internal static bool IsDormantRouteDue(Route route, double currentUT)
        {
            if (route == null)
                return false;
            return route.CreatedUT < 0.0 || currentUT >= route.CreatedUT;
        }

        /// <summary>
        /// The route's source-tree id set: every non-empty
        /// <c>SourceRefs[].TreeId</c> plus <see cref="Route.BackingMissionTreeId"/>.
        /// Null/empty ids are never added, so two tree-less routes can never
        /// "share" a vacuous tree.
        /// </summary>
        internal static HashSet<string> TreeIdSet(Route route)
        {
            var set = new HashSet<string>(StringComparer.Ordinal);
            if (route == null)
                return set;
            if (route.SourceRefs != null)
            {
                for (int i = 0; i < route.SourceRefs.Count; i++)
                {
                    var sref = route.SourceRefs[i];
                    if (sref != null && !string.IsNullOrEmpty(sref.TreeId))
                        set.Add(sref.TreeId);
                }
            }
            if (!string.IsNullOrEmpty(route.BackingMissionTreeId))
                set.Add(route.BackingMissionTreeId);
            return set;
        }

        /// <summary>
        /// True when a committed route occupies any of the dormant route's
        /// source trees (set intersection over <see cref="TreeIdSet"/>). Used
        /// as the materialize drop guard: the player re-created a route over
        /// that tree during the re-fly, and live intent wins (also preserves
        /// the one-route-binds-one-tree invariant behind
        /// <c>RouteTreeGuard</c>).
        /// </summary>
        internal static bool IsTreeOccupied(Route dormant, IReadOnlyList<Route> committedRoutes)
        {
            if (dormant == null || committedRoutes == null || committedRoutes.Count == 0)
                return false;
            HashSet<string> mine = TreeIdSet(dormant);
            if (mine.Count == 0)
                return false;
            for (int i = 0; i < committedRoutes.Count; i++)
            {
                Route other = committedRoutes[i];
                if (other == null)
                    continue;
                foreach (string treeId in TreeIdSet(other))
                {
                    if (mine.Contains(treeId))
                        return true;
                }
            }
            return false;
        }

        /// <summary>
        /// Resets a dormant route to the fresh-creation runtime state for
        /// materialization, PRESERVING the definition (Id, Name, sources,
        /// stops, manifests, cadence, priority, <see cref="Route.CreatedUT"/>,
        /// origin flags, backing-mission fields) and the
        /// <see cref="Route.LinkedRouteId"/> former-partner hint (the caller
        /// resolves re-link vs sever). Mutates and returns the same instance.
        ///
        /// <para>Rationale: the abandoned future's counters and anchors
        /// describe cycles the surviving timeline never ran (their route events
        /// were Rec-1-retired); a stale cursor against a rebased loop clock
        /// silently swallows or mass-fires cycles. Materializing
        /// <see cref="RouteStatus.Paused"/> matches routes-are-created-Paused
        /// and avoids surprise dispatches into a diverged world; the player's
        /// re-activation is a recorded RouteResumed timeline event. A route with
        /// <see cref="Route.RunsWhenBack"/> is switched on by the caller right after.</para>
        /// </summary>
        internal static Route ResetToFreshForMaterialize(Route route)
        {
            if (route == null)
                return null;

            route.TransitionTo(RouteStatus.Paused, "dormant-materialize");
            route.PreMissingStatus = RouteStatus.Active;
            // Fresh-creation schedule anchor: the abandoned-future dispatch stamp
            // must not survive (TryActivate only pulls a stale value UP, so a
            // far-future NextDispatchUT would stall the legacy dispatch path
            // until the abandoned UT). CreatedUT is the route's timeline anchor;
            // activation pulls it up to the live UT.
            route.NextDispatchUT = route.CreatedUT >= 0.0 ? route.CreatedUT : 0.0;
            route.CompletedCycles = 0;
            route.SkippedCycles = 0;
            route.LastObservedLoopCycleIndex = -1;
            route.WindowAnchorCycleIndex = -1;
            route.ReaimWindowBasisEngaged = false;
            route.ClearBackingClock();
            route.SettleOnTodaysTiming();
            route.ShipsFromUT = double.NaN;
            route.OpenRuns = null;
            route.DroppedRunIds = null;
            route.ClearLadderBase();
            route.ClearLaunchChecks();
            route.CursorSeedPending = false;
            route.CursorSeedFromUT = double.NaN;
            route.LoopAnchorUT = route.LoopRules107FromUT = -1.0;
            route.CurrentCycleStartUT = null;
            route.CurrentSegmentIndex = -1;
            route.PendingDeliveryUT = null;
            route.PendingStopIndex = -1;
            route.NextEligibilityCheckUT = null;
            route.PauseAfterCurrentCycle = false;
            route.SendOnceArmed = false;
            route.LastConsumedPartnerCycle = 0;
            route.ClearHold("dormant-materialize");
            route.LastPartialDeliverySummary = null;
            route.LastPartialDeliveryUT = -1.0;
            route.LastPartialDeliveryCycleId = null;
            RouteOrchestrator.ResetStopFireStateReturningChanged(route);
            return route;
        }

        /// <summary>
        /// Whether the player has this route switched on for repeated runs. A route stopped by a
        /// missing or changed recording or a lost depot answers by the state it recovers to, and a
        /// single ordered run (Send, or a pause armed for the end of the run) is not switched on.
        /// Pure.
        /// </summary>
        internal static bool IsSwitchedOn(Route route)
        {
            if (route == null || route.SendOnceArmed || route.PauseAfterCurrentCycle)
                return false;
            bool stopped = RouteStore.IsSourceProblemStatus(route.Status)
                || route.Status == RouteStatus.EndpointLost;
            return (stopped ? route.PreMissingStatus : route.Status) != RouteStatus.Paused;
        }

        /// <summary>
        /// Shared rewind-seam route-store reconciliation, used by BOTH rewind
        /// exits so they cannot drift: the Re-Fly seam
        /// (<c>ReconciliationBundle.Restore(cutoff)</c>, passing the bundle's
        /// captured route lists) and the go-back seam
        /// (<c>ParsekScenario.HandleRewindOnLoad</c>, passing snapshots of the
        /// live <see cref="RouteStore"/> lists — RouteStore is preserved
        /// in memory across in-session loads, so on a go-back the live lists
        /// ARE the pre-rewind capture).
        ///
        /// <para>Steps (extracted verbatim from the Restore(cutoff) seam):
        /// <see cref="Classify"/> committed vs dormant at the cutoff;
        /// dormanting hygiene (<see cref="RouteStore.DropRouteEscrow"/> +
        /// two-sided link severing, the dormant entry keeping its
        /// <see cref="Route.LinkedRouteId"/> as the former-partner hint for
        /// the materialize-time re-link); per-kept-route reconcile
        /// (<see cref="ResetCycleStateForRewind"/>,
        /// <see cref="DeriveTimelineStatus"/> +
        /// <see cref="ApplyDerivedTimelineStatus"/>,
        /// <see cref="ClearArmedOneShotFlags"/>,
        /// <see cref="ReconstructCycleCounters"/>); then
        /// <see cref="RouteStore.InstallRoutesAtRewind"/>. Each production caller follows it
        /// with the loop-position restore from the loaded save's route copy
        /// (<c>RouteLoadReconcile.RestoreLoopPositionAtRewindExit</c> on the two
        /// rewind exits, <c>RestoreLoopPositionFromSave</c> on an in-session load),
        /// which the cursor reset needs to avoid a double fire.</para>
        ///
        /// <para><b>OnLoad-safe:</b> emits NO route events (only Route
        /// instance mutation, escrow drop, list install, and logging), so the
        /// go-back caller can run it inside <c>OnLoad</c>.
        /// <paramref name="keptActions"/> is the POST-retire route event list
        /// (every event already satisfies UT &lt;= cutoff); null is
        /// tolerated (treated as empty).
        /// <paramref name="logTag"/>/<paramref name="logPrefix"/> keep each
        /// caller's log lines grep-stable ("ReconciliationBundle"/"Restore"
        /// vs "Rewind"/"OnLoad go-back").
        /// <paramref name="forceDormantRouteIds"/> (null on both rewind exits) is
        /// handed to <see cref="Classify"/>. <paramref name="runningRoutesRunWhenBack"/> (a Re-Fly's
        /// start and its discard, owner ruling 2026-12-27, and the go-back rewind, 2026-12-29) marks each
        /// route it puts to sleep while switched on (<see cref="IsSwitchedOn"/>) to switch itself on
        /// when it comes back; on the other exits (a stock revert) it comes back Paused. A route already asleep keeps its mark.</para>
        /// </summary>
        internal static void ReconcileStoreAtRewind(
            IReadOnlyList<Route> capturedCommitted,
            IReadOnlyList<Route> capturedDormant,
            double cutoffUT,
            IReadOnlyList<RouteEvent> keptActions,
            string logTag,
            string logPrefix,
            ICollection<string> forceDormantRouteIds = null,
            bool runningRoutesRunWhenBack = false)
        {
            Classify(
                capturedCommitted,
                capturedDormant,
                cutoffUT,
                out List<Route> keptRoutes,
                out List<Route> dormantRoutes,
                forceDormantRouteIds);

            int newlyDormant = dormantRoutes.Count - (capturedDormant?.Count ?? 0);
            int reconciled = 0;

            int runWhenBack = 0;
            if (capturedCommitted != null)
            {
                var asleep = new HashSet<Route>(dormantRoutes);
                for (int i = 0; i < capturedCommitted.Count; i++)
                {
                    Route r = capturedCommitted[i];
                    if (r == null || !asleep.Contains(r))
                        continue;
                    r.RunsWhenBack = runningRoutesRunWhenBack && IsSwitchedOn(r);
                    if (r.RunsWhenBack)
                        runWhenBack++;
                }
            }

            // Dormanting hygiene: drop escrow + sever the committed
            // partner's back-reference (RemoveRoute-style); the dormant
            // entry keeps its LinkedRouteId as a former-partner hint for
            // the materialize-time re-link.
            for (int i = 0; i < dormantRoutes.Count; i++)
            {
                Route d = dormantRoutes[i];
                RouteStore.DropRouteEscrow(d.Id);
                for (int j = 0; j < keptRoutes.Count; j++)
                {
                    Route kept = keptRoutes[j];
                    if (kept != null && string.Equals(kept.LinkedRouteId, d.Id, StringComparison.Ordinal))
                    {
                        kept.LinkedRouteId = null;
                        kept.LastConsumedPartnerCycle = 0;
                    }
                }
            }

            // Pre-cutoff kept routes: reconcile abandoned-future cycle
            // state, then derive the timeline-correct pause state from the
            // kept RoutePaused/RouteResumed rows, drop armed one-shot
            // flags (they cannot be timestamped, so they never survive
            // time travel), and reconstruct the cycle counters from the
            // kept dispatch/delivery rows.
            Dictionary<string, List<RouteEvent>> keptRowsByRoute = GroupByRoute(keptActions);
            int derivedPaused = 0;
            int derivedActive = 0;
            int oneShotFlagsCleared = 0;
            int countersReconstructed = 0;
            for (int i = 0; i < keptRoutes.Count; i++)
            {
                Route kept = keptRoutes[i];
                if (ResetCycleStateForRewind(kept, cutoffUT))
                    reconciled++;
                List<RouteEvent> keptRows = null;
                if (!string.IsNullOrEmpty(kept.Id))
                    keptRowsByRoute.TryGetValue(kept.Id, out keptRows);
                RouteTimelineStatus derived = DeriveTimelineStatus(kept.Id, keptRows);
                if (ApplyDerivedTimelineStatus(kept, derived))
                {
                    if (derived == RouteTimelineStatus.Paused)
                        derivedPaused++;
                    else
                        derivedActive++;
                }
                if (ClearArmedOneShotFlags(kept))
                    oneShotFlagsCleared++;
                if (ReconstructCycleCounters(kept, keptRows))
                    countersReconstructed++;
            }

            RouteStore.InstallRoutesAtRewind(keptRoutes, dormantRoutes);
            if (newlyDormant > 0 || reconciled > 0)
            {
                ParsekLog.Info(logTag,
                    logPrefix + ": routes at rewind cutoff " +
                    cutoffUT.ToString("R", IC) +
                    $": kept={keptRoutes.Count} (reconciled={reconciled}) " +
                    $"dormant={dormantRoutes.Count} (newly={newlyDormant}" +
                    (runWhenBack > 0 ? $", runWhenBack={runWhenBack}" : string.Empty) +
                    (forceDormantRouteIds != null && forceDormantRouteIds.Count > 0
                        ? $", createdAfterTheSave={forceDormantRouteIds.Count}"
                        : string.Empty) + ")");
            }
            if (keptRoutes.Count > 0)
            {
                ParsekLog.Info(logTag,
                    logPrefix + ": kept-route status fidelity at cutoff " +
                    cutoffUT.ToString("R", IC) +
                    $": derivedPaused={derivedPaused} derivedActive={derivedActive} " +
                    $"oneShotFlagsCleared={oneShotFlagsCleared} " +
                    $"countersReconstructed={countersReconstructed}");
            }
        }
    }
}
