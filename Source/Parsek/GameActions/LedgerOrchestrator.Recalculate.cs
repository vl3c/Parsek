using System;
using System.Collections.Generic;
using System.Globalization;
using KscActionExpectation = Parsek.KscActionExpectationClassifier.KscActionExpectation;

namespace Parsek
{
    internal static partial class LedgerOrchestrator
    {
        /// <summary>
        /// Full recalculation from ledger to engine to KSP state patch.
        /// Called on: commit, rewind, warp exit, KSP load.
        /// </summary>
        /// <param name="utCutoff">
        /// Optional UT cutoff forwarded to <see cref="RecalculationEngine.Recalculate"/>.
        /// When non-null, actions with <c>UT &gt; utCutoff</c> are excluded from the walk
        /// (seed actions always survive). Callers that are not rewind-driven pass no
        /// argument and get <c>null</c> — the default walk-everything behavior. The
        /// rewind paths (<c>HandleRewindOnLoad</c> + <c>ApplyRewindResourceAdjustment</c>)
        /// pass the adjusted rewind UT explicitly; <c>RecalculateAndPatch</c> never
        /// consults <see cref="RewindContext"/> itself, so callers must supply the
        /// cutoff at the call site before <see cref="RewindContext.EndRewind"/> clears
        /// the global.
        /// </param>
        /// <param name="deadlineClockUT">
        /// Optional instant contract deadlines are judged against when it differs from the
        /// walk cutoff (the Re-Fly invoke walk: cutoff <c>double.MaxValue</c>, clock = the
        /// live UT). Null keeps the cutoff as the deadline clock.
        /// </param>
        /// <param name="reFlyDiscard">
        /// True only for the recalculation that follows a Re-Fly discard which already removed
        /// the attempt's rows and ended the session (rewind design section 2.12 Rule 3): the
        /// stock pools still carry what the attempt earned or spent, and the patch must take
        /// them back to the ledger's values, so it is an authoritative reduction although the
        /// marker is already gone.
        /// </param>
        internal static void RecalculateAndPatch(
            double? utCutoff = null,
            bool suppressSuspiciousDrawdownWarnings = false,
            double? deadlineClockUT = null,
            bool reFlyDiscard = false)
        {
            RecalculateAndPatchCore(
                utCutoff,
                bypassPatchDeferral: utCutoff.HasValue,
                authoritativeRepeatableRecordState: utCutoff.HasValue,
                techPatchCutoff: utCutoff,
                suppressSuspiciousDrawdownWarnings: suppressSuspiciousDrawdownWarnings,
                deadlineClockUT: deadlineClockUT,
                reFlyDiscard: reFlyDiscard);
        }

        /// <summary>
        /// Current-timeline recalculation that filters the walk to the supplied live UT
        /// without opting into rewind-only patch side effects. This preserves
        /// pending/live-tree patch deferral and same-branch repeatable-record
        /// preservation while keeping resources/contracts/facilities at the live
        /// game clock instead of the full future timeline.
        /// </summary>
        internal static void RecalculateAndPatchForCurrentTimelineUT(
            double utCutoff,
            string reason = null,
            bool reFlyDiscard = false)
        {
            if (!string.IsNullOrEmpty(reason))
            {
                ParsekLog.Info(Tag,
                    $"Current-UT ledger recalculation: reason={reason} cutoffUT={utCutoff.ToString("R", CultureInfo.InvariantCulture)}");
            }

            RecalculateAndPatchCore(
                utCutoff,
                bypassPatchDeferral: false,
                authoritativeRepeatableRecordState: false,
                techPatchCutoff: utCutoff,
                suppressSuspiciousDrawdownWarnings: true,
                reFlyDiscard: reFlyDiscard);
        }

        /// <summary>
        /// Back-compat wrapper for existing post-rewind scene-load call sites/tests.
        /// </summary>
        internal static void RecalculateAndPatchForPostRewindFlightLoad(double utCutoff)
        {
            RecalculateAndPatchForCurrentTimelineUT(utCutoff, "post-rewind-load");
        }

        /// <summary>
        /// Post-time-jump recalculation that filters the committed ledger to the
        /// newly selected UT without opting into rewind-only patch side effects.
        /// This preserves pending/live-tree patch deferral and same-branch
        /// repeatable-record preservation while keeping resources/contracts/facilities
        /// at the jump target instead of at the full future timeline.
        /// </summary>
        internal static void RecalculateAndPatchForTimeJump(double utCutoff)
        {
            // A forward jump (Warp to, the Missions / Recordings fast-forward, the Tracking
            // Station FF) moves the clock past committed-future rows the same way the clock
            // cursor does, so the reached rows get the same treatment; a backward jump
            // reaches none of them.
            // A held live-event walk came first in the per-request order, so it walks before
            // the floor can expire (RunAsClockAdvance drains too late for that).
            LiveRecalcBatch.DrainBeforeOtherWalk(RecalculateAndPatchForLiveTimelineEvent);
            ExpireHeldThroughFloorAtTrustedClock(utCutoff, "time-jump");
            RunAsClockAdvance(() => RecalculateAndPatchForCurrentTimelineUT(utCutoff, "time-jump"));
        }

        /// <param name="reFlyDiscard">See <see cref="RecalculateAndPatch(double?, bool, double?, bool)"/>:
        /// set only by a Re-Fly discard path, after it removed the attempt's rows.</param>
        internal static void RecalculateAndPatchForCurrentTimelineIfFutureActions(
            double currentUT,
            string reason,
            bool reFlyDiscard = false)
        {
            string safeReason = string.IsNullOrEmpty(reason) ? "current-timeline" : reason;
            // BUG-F guard: never cut off at a non-positive (not-yet-initialized) clock value.
            // A UT of 0 during an early load/seed pass would otherwise filter out an entire
            // established career as "future". In-session callers always pass a valid UT, so
            // this only changes behavior on the not-ready path (falls back to full replay).
            bool currentUtReady = IsCurrentUtReadyForCutoff(currentUT);
            bool hasFutureActions = currentUtReady && HasActionsAfterUT(currentUT);
            if (hasFutureActions)
            {
                RecalculateAndPatchForCurrentTimelineUT(currentUT, safeReason, reFlyDiscard);
                return;
            }

            ParsekLog.Verbose(Tag,
                "Current-timeline recalc: full replay (cutoffUT=null) — reason=" + safeReason +
                " currentUT=" + currentUT.ToString("R", CultureInfo.InvariantCulture) +
                " currentUtReady=" + currentUtReady);
            RecalculateAndPatch(reFlyDiscard: reFlyDiscard);
        }

        /// <summary>
        /// Pure: true when a commit walk may judge the committed future against the live
        /// clock. False while <c>ParsekScenario.OnLoad</c> runs (the live clock is still the
        /// pre-load one there, QL-1; the load's own in-session or deferred-seed recalculation
        /// walks at the loaded clock right after) and while a rewind's UT adjustment is
        /// pending (the clock is not yet the rewind target's).
        /// </summary>
        internal static bool ShouldCommitWalkUseLiveClock(
            bool onLoadInProgress, bool rewindUtAdjustmentPending)
        {
            return !onLoadInProgress && !rewindUtAdjustmentPending;
        }

        /// <summary>
        /// The ledger walk of a commit (TREE-COMMIT-WALKS-PAST-THE-CLOCK). With committed rows
        /// ahead of the live clock (after a rewind) the walk is cut at the clock, so KSP gets
        /// the career state at now and the committed future stays committed; with none it is
        /// the same full walk as before. The derived fields the post-walk reconciliation reads
        /// are filled either way: a cutoff walk fills the rows it walks, and its projection walk
        /// fills the rows past the cutoff.
        /// <para>Inside OnLoad (ONLOAD-COMMIT-WALK-PATCHES-THE-FUTURE) the walk is full, for the
        /// derived fields, and writes nothing into KSP: the live clock there is the pre-load one,
        /// so a full patch would put the committed future (reputation, world-firsts, subject
        /// science) into stock until the load's own walk at the loaded clock took it out. The
        /// load's walk is the one patch (<c>RecalculateLedgerForInSessionLoad</c> in the same
        /// OnLoad, the Cold deferred seed after it); <see cref="IsLoadCommitPatchOwed"/> stays set
        /// until a walk reaches its patch decision, and
        /// <see cref="PayOwedLoadCommitPatch"/> is the fallback when none did.</para>
        /// </summary>
        private static void RecalculateAndPatchAfterCommit(string reason)
        {
            bool onLoad = ParsekScenario.IsOnLoadInProgress;
            bool rewindAdjust = RecordingStore.RewindUTAdjustmentPending;
            if (onLoad)
            {
                ParsekLog.Info(Tag,
                    "Commit ledger walk during OnLoad: full walk, KSP state patch left to the load's own walk " +
                    "at the loaded clock - reason=" + reason +
                    " rewindUTAdjustmentPending=" + rewindAdjust);
                RecalculateAndPatchCore(
                    utCutoff: null,
                    bypassPatchDeferral: false,
                    authoritativeRepeatableRecordState: false,
                    techPatchCutoff: null,
                    patchLeftToLoadWalkReason: reason);
                return;
            }
            if (!ShouldCommitWalkUseLiveClock(onLoad, rewindAdjust))
            {
                ParsekLog.Verbose(Tag,
                    "Commit ledger walk: full replay (cutoffUT=null), live clock not trusted - reason=" +
                    reason + " onLoadInProgress=" + onLoad +
                    " rewindUTAdjustmentPending=" + rewindAdjust);
                RecalculateAndPatch();
                return;
            }

            RecalculateAndPatchForCurrentTimelineIfFutureActions(
                ParsekScenario.GetCurrentTimelineUTForLedgerRecalc(), reason);
        }

        /// <summary>The patch-deferral reason a commit walk inside OnLoad logs.</summary>
        internal const string LoadCommitPatchLeftReason = "left to the load's walk";

        /// <summary>Reason of the fallback walk <see cref="PayOwedLoadCommitPatch"/> runs.</summary>
        internal const string OwedLoadCommitPatchReason = "owed-load-commit-patch";

        /// <summary>
        /// True while a commit walk inside OnLoad has left its KSP patch to the load's own walk
        /// and no walk has reached its patch decision since (ONLOAD-COMMIT-WALK-PATCHES-THE-FUTURE).
        /// </summary>
        internal static bool IsLoadCommitPatchOwed => loadCommitPatchOwed;

        private static void MarkLoadCommitPatchOwed(string reason)
        {
            loadCommitPatchOwed = true;
            // Same head as the ordinary deferral line, which the offline ledger audit reads as
            // a walk that did not patch.
            ParsekLog.Verbose(Tag,
                "RecalculateAndPatch: deferred KSP state patch (" + LoadCommitPatchLeftReason +
                ": commit inside OnLoad, reason=" + reason + "); owed until the next walk patches");
        }

        private static void ClearLoadCommitPatchOwed(string patchDeferralReason)
        {
            if (!loadCommitPatchOwed)
                return;
            loadCommitPatchOwed = false;
            ParsekLog.Info(Tag,
                "RecalculateAndPatch: the KSP state patch an OnLoad commit left owed is this walk's " +
                (string.IsNullOrEmpty(patchDeferralReason)
                    ? "(patched)"
                    : "(deferred: " + patchDeferralReason + ")"));
        }

        /// <summary>
        /// Pure: true when the fallback for an owed OnLoad-commit patch may run now: a patch is
        /// owed, no OnLoad runs, no rewind UT adjustment and no deferred load walk is pending
        /// (each of those patches itself), the currency modules have loaded and the clock is
        /// real.
        /// </summary>
        internal static bool ShouldPayOwedLoadCommitPatch(
            bool owed, bool onLoadInProgress, bool rewindUtAdjustmentPending,
            bool deferredLoadWalkPending, bool currenciesLoaded, bool clockReady)
        {
            return owed && !onLoadInProgress && !rewindUtAdjustmentPending
                && !deferredLoadWalkPending && currenciesLoaded && clockReady;
        }

        /// <summary>
        /// The fallback when the walk an OnLoad commit left its KSP patch to did not run (the
        /// load stopped between the commit and its own walk): one current-timeline walk at the
        /// live clock, the walk the load would have run. One-shot: the owed mark is cleared
        /// before the walk, so a walk that throws is not retried every frame.
        /// <paramref name="loadWalkSkippedByDesign"/> is true when the load's walk returned early on
        /// purpose (a sandbox has no currency to seed): the same walk, logged at Info, because
        /// the Warn is for a load that stopped.
        /// </summary>
        internal static void PayOwedLoadCommitPatch(double currentUT, bool cutoffScene,
            bool loadWalkSkippedByDesign = false)
        {
            if (!loadCommitPatchOwed)
                return;
            loadCommitPatchOwed = false;
            string detail = "patching now at currentUT=" + currentUT.ToString("R", CultureInfo.InvariantCulture) +
                " cutoffScene=" + cutoffScene;
            if (loadWalkSkippedByDesign)
                ParsekLog.Info(Tag,
                    "An OnLoad commit left its KSP state patch to the load's own walk, which skipped by design " +
                    "(no currency to seed): " + detail);
            else
                ParsekLog.Warn(Tag,
                    "An OnLoad commit left its KSP state patch to the load's own walk, which did not run: " + detail);
            if (cutoffScene)
                RecalculateAndPatchForCurrentTimelineIfFutureActions(currentUT, OwedLoadCommitPatchReason);
            else
                RecalculateAndPatch();
        }

        /// <summary>
        /// The cheap crossed-an-end check for time passing OUTSIDE the paths that already
        /// recalculate (scene load, commit, rewind, flight warp exit): the KSC and
        /// Tracking Station clocks and the crew-assignment dialog opening. Compares
        /// <paramref name="nowUT"/> with the earliest time-based reservation release the
        /// last walk left pending (<see cref="KerbalsModule.NextReservationReleaseUT"/>)
        /// and, only when the clock has reached it, runs the ordinary current-timeline
        /// recalculation once. Everything per call is two double comparisons; a full
        /// recalculation happens once per crossed release, never per frame.
        /// Returns true when it recalculated.
        /// </summary>
        internal static bool RecalculateIfKerbalReservationReleaseDue(double nowUT, string reason)
            => RecalculateIfKerbalReservationReleaseDue(nowUT, reason, null);

        /// <summary><paramref name="beforeWalk"/> runs only when the release walks, right
        /// before the walk (the flight clock's rewatch log boundary).</summary>
        internal static bool RecalculateIfKerbalReservationReleaseDue(
            double nowUT, string reason, Action beforeWalk)
        {
            var kerbals = kerbalsModule;
            if (kerbals == null) return false;
            double next = kerbals.NextReservationReleaseUT;
            double lastTriggered = KerbalsModule.ResolveLastTriggeredReleaseUT(
                lastTriggeredReservationReleaseUT,
                kerbals.PostWalkCount,
                postWalkCountAfterReservationReleaseTrigger);
            bool releaseDue = KerbalsModule.IsReservationReleaseDue(nowUT, next, lastTriggered);
            if (!releaseDue && !kerbals.IsCoverRecheckDue())
                return false;
            // A load or a rewind's UT adjustment in progress is not a clock to act on; the
            // load / post-rewind recalculation that follows judges the right instant.
            if (ParsekScenario.IsOnLoadInProgress || RecordingStore.RewindUTAdjustmentPending)
                return false;

            kerbals.ClearCoverRecheck();
            if (releaseDue)
                lastTriggeredReservationReleaseUT = next;
            string safeReason = string.IsNullOrEmpty(reason) ? "reservation-release" : reason;
            ParsekLog.Info(Tag,
                "Kerbal reservation release due: nextReleaseUT="
                + next.ToString("R", CultureInfo.InvariantCulture)
                + " nowUT=" + nowUT.ToString("R", CultureInfo.InvariantCulture)
                + " reason=" + safeReason + (releaseDue ? "" : " (seats only)") + " - recalculating");
            try
            {
                beforeWalk?.Invoke();
                RecalculateAndPatchForCurrentTimelineIfFutureActions(nowUT, safeReason);
            }
            finally
            {
                // Noted when the walk throws too, or the next frame would run it again. The next
                // walk that finishes, for any reason, re-arms the release if it is still due.
                var after = kerbalsModule;
                postWalkCountAfterReservationReleaseTrigger = after != null ? after.PostWalkCount : -1;
            }
            return true;
        }

        /// <summary>
        /// Recalculates after a live KSC/flight event has just been written to the
        /// ledger. If committed actions still exist after the event UT, keep the walk
        /// cutoff at that live UT so future rewards are not patched into KSP early.
        /// </summary>
        internal static void RecalculateAndPatchForLiveTimelineEvent(
            double eventUT,
            string reason)
        {
            string safeReason = string.IsNullOrEmpty(reason) ? "live-event" : reason;
            // LEDGER-RECOVERY-RECALC-PER-SUBJECT: inside one stock recovery call the walk
            // runs once, when the batch closes, after every row of the recovery is in.
            if (LiveRecalcBatch.TryAbsorb(
                    eventUT, safeReason, clockAdvanceRecalcInProgress, DescribeLiveRecalcCoalesceRefusal))
                return;
            bool hasFuture = HasActionsAfterUT(eventUT);
            ParsekLog.Verbose(Tag,
                $"Live-event recalc decision: reason={safeReason} eventUT={eventUT.ToString("R", CultureInfo.InvariantCulture)} " +
                $"hasFutureLedgerActions={hasFuture}");

            if (hasFuture)
            {
                RecalculateAndPatchForCurrentTimelineUT(eventUT, safeReason);
                return;
            }

            RecalculateAndPatch();
        }

        /// <summary>
        /// Why a live-event recalculation must walk at once instead of joining the open
        /// <see cref="LiveRecalcBatch"/>, or null to join it. A walk first takes the
        /// once-per-save captures it still owes (<see cref="PrepareRecalculationWalk"/>), and
        /// those read live stock state and the rows already in the ledger: moving that walk to
        /// the end of the batch would move the moment of the capture. Each capture counts as
        /// settled once taken, or (the stock module captures read) when its stock source is
        /// absent, so the capture defers whatever the moment. A currency seed is settled the same
        /// way in a game mode that never creates its pool
        /// (<see cref="PoolNeverCreatedInThisMode"/>). The live probes are read only for a
        /// capture not yet taken.
        /// </summary>
        internal static string DescribeLiveRecalcCoalesceRefusal()
        {
            bool progressSettled = Ledger.ProgressSeed.Captured
                || !ReadProgressSeedProbe().TrackerPresent;
            bool subjectSettled = Ledger.SubjectSeed.Captured
                || !ReadSubjectSeedProbe().RndPresent;
            bool contractSettled = Ledger.ContractAdoption.Captured
                || !ReadContractAdoptionProbe().ContractSystemPresent;
            return LiveRecalcBatch.DecideCoalesceRefusal(
                fundsSeedDone || PoolNeverCreatedInThisMode(CurrencySingletons.Funding),
                scienceSeedDone || PoolNeverCreatedInThisMode(CurrencySingletons.ResearchAndDevelopment),
                repSeedDone || PoolNeverCreatedInThisMode(CurrencySingletons.Reputation),
                progressSettled,
                subjectSettled,
                contractSettled,
                Ledger.OpenGapTakeover != null);
        }

        /// <summary>
        /// True when stock creates no <paramref name="pool"/> in the current game mode (Science
        /// mode has no funds and no reputation) and none is live, so its seed can never be
        /// captured. An unknown mode counts every pool as created.
        /// </summary>
        private static bool PoolNeverCreatedInThisMode(CurrencySingletons pool)
        {
            return (CurrencyScenarioReadiness.ExpectedForCurrentGame() & pool) == CurrencySingletons.None
                && (CurrencyScenarioReadiness.PresentNow() & pool) == CurrencySingletons.None;
        }

        /// <summary>
        /// The clock cursor's recalculation (<see cref="CareerLedgerClockCursor"/>, the Space
        /// Center and Tracking Station warp). Same walk as
        /// <see cref="RecalculateAndPatchForLiveTimelineEvent"/>, plus one thing: the
        /// committed-future rows the clock just reached (rows past the previous applied
        /// patch's cutoff, so stock never charged them) are what moves the running pools
        /// away from live, which the drawdown guard would otherwise refuse as a missing
        /// channel. Such a crossing passes the guard when live still holds what the last
        /// patch left (nothing outside the ledger moved it), so the rows apply once; any
        /// other divergence still clamps.
        /// </summary>
        internal static void RecalculateAndPatchForClockAdvance(double currentUT, string reason)
        {
            // A held live-event walk came first in the per-request order: it walks under the
            // held-through floor it would have seen, before the clock expires that floor.
            LiveRecalcBatch.DrainBeforeOtherWalk(RecalculateAndPatchForLiveTimelineEvent);
            ExpireHeldThroughFloorAtTrustedClock(currentUT, reason ?? "clock-advance");
            RunAsClockAdvance(() => RecalculateAndPatchForLiveTimelineEvent(currentUT, reason));
        }

        /// <summary>
        /// Drops the ledger held-through UT once the clock that moves forward has reached it
        /// (<see cref="LedgerHeldWindow.ExpireIfClockPassed"/>). Not inside OnLoad or while a
        /// rewind's UT adjustment is pending: the Planetarium reads a stale clock there.
        /// </summary>
        private static void ExpireHeldThroughFloorAtTrustedClock(double clockUT, string site)
        {
            if (!LedgerHeldWindow.IsSet)
                return;
            if (ParsekScenario.IsOnLoadInProgress || RecordingStore.RewindUTAdjustmentPending)
                return;
            LedgerHeldWindow.ExpireIfClockPassed(clockUT, site);
        }

        private static void RunAsClockAdvance(Action recalc)
        {
            // A live-event recalculation the open batch holds ran before this clock advance in
            // the per-request order, so it walks now, outside the clock-advance flag.
            LiveRecalcBatch.DrainBeforeOtherWalk(RecalculateAndPatchForLiveTimelineEvent);
            bool previous = clockAdvanceRecalcInProgress;
            clockAdvanceRecalcInProgress = true;
            try
            {
                recalc();
            }
            finally
            {
                clockAdvanceRecalcInProgress = previous;
            }
        }

        /// <summary>
        /// Forgets the committed-future snapshot. A load replaces the live pools with the
        /// save's, so rows that were ahead of the clock at a patch before the load prove
        /// nothing about what the loaded save charged.
        /// </summary>
        internal static void InvalidateCommittedFutureSnapshot(string reason)
        {
            if (committedFutureSnapshotValid || committedFutureActionIdsAtLastPatch.Count > 0)
            {
                ParsekLog.Verbose(Tag,
                    $"Committed-future snapshot cleared: reason={reason ?? "unspecified"} " +
                    $"rows={committedFutureActionIdsAtLastPatch.Count.ToString(CultureInfo.InvariantCulture)}");
            }
            committedFutureActionIdsAtLastPatch.Clear();
            committedFutureSnapshotValid = false;
        }

        /// <summary>
        /// Records which rows were still ahead of the clock when this patch was applied:
        /// every non-seed row past <paramref name="utCutoff"/>, none on a full walk.
        /// </summary>
        internal static void CaptureCommittedFutureSnapshot(List<GameAction> actions, double? utCutoff)
        {
            committedFutureActionIdsAtLastPatch.Clear();
            committedFutureSnapshotValid = true;
            if (!utCutoff.HasValue || actions == null)
                return;
            double cutoff = utCutoff.Value;
            for (int i = 0; i < actions.Count; i++)
            {
                var a = actions[i];
                if (a == null || string.IsNullOrEmpty(a.ActionId)) continue;
                if (RecalculationEngine.IsSeedType(a.Type)) continue;
                if (a.UT > cutoff)
                    committedFutureActionIdsAtLastPatch.Add(a.ActionId);
            }
        }

        /// <summary>
        /// Pure split: the rows of <paramref name="actions"/> that were committed future at
        /// the last applied patch (<paramref name="futureAtLastPatch"/>) and are now within
        /// <paramref name="cutoff"/>, and every other row. Seeds always stay.
        /// </summary>
        internal static List<GameAction> SplitCrossedCommittedFutureRows(
            List<GameAction> actions, ICollection<string> futureAtLastPatch, double cutoff,
            out List<GameAction> crossed)
        {
            crossed = new List<GameAction>();
            var rest = new List<GameAction>(actions != null ? actions.Count : 0);
            if (actions == null)
                return rest;
            for (int i = 0; i < actions.Count; i++)
            {
                var a = actions[i];
                if (a == null) continue;
                if (futureAtLastPatch != null
                    && !RecalculationEngine.IsSeedType(a.Type)
                    && a.UT <= cutoff
                    && !string.IsNullOrEmpty(a.ActionId)
                    && futureAtLastPatch.Contains(a.ActionId))
                {
                    crossed.Add(a);
                    continue;
                }
                rest.Add(a);
            }
            return rest;
        }

        /// <summary>
        /// Pure: the KerbalHire rows of <paramref name="reached"/> the walk charges, in order.
        /// A hire the walk already owns (design 3.15 step 6, judged over
        /// <paramref name="actions"/>) is not charged, so it makes nobody: a kerbal dismissed
        /// since the purchase that owns him is not hired for free, and a debug-menu creation
        /// row owned by a later-captured plain hire of the same name stays that hire's.
        /// </summary>
        internal static List<GameAction> CollectChargedHireRows(
            IList<GameAction> reached, IReadOnlyList<GameAction> actions, out int ownedHires)
        {
            ownedHires = 0;
            var rows = new List<GameAction>();
            if (reached == null)
                return rows;
            HashSet<GameAction> ownedPurchases = null;
            for (int i = 0; i < reached.Count; i++)
            {
                GameAction a = reached[i];
                if (a == null || a.Type != GameActionType.KerbalHire || string.IsNullOrEmpty(a.KerbalName))
                    continue;
                if (ownedPurchases == null)
                    ownedPurchases = PurchaseStateRule.CollectAlreadyOwned(actions);
                if (ownedPurchases.Contains(a))
                    ownedHires++;
                else
                    rows.Add(a);
            }
            return rows;
        }

        /// <summary>
        /// For a clock-advance recalc: the committed-future rows (at the last applied patch)
        /// this advance reaches, or null when it reaches none (the guard then runs
        /// unchanged). The pool patches treat such a crossing as authoritative only when live
        /// still holds what the stock pool reference last wrote
        /// (<see cref="KspStatePatcher.IsLiveUnchangedSinceLastPatch"/>).
        /// </summary>
        private static KspStatePatcher.ClockCrossing ComputeClockCrossing(
            List<GameAction> actions, double? utCutoff)
        {
            if (!committedFutureSnapshotValid || committedFutureActionIdsAtLastPatch.Count == 0)
                return null;
            double cutoff = utCutoff ?? double.MaxValue;
            List<GameAction> crossed;
            SplitCrossedCommittedFutureRows(
                actions, committedFutureActionIdsAtLastPatch, cutoff, out crossed);
            if (crossed.Count == 0)
                return null;

            var crossing = new KspStatePatcher.ClockCrossing { CrossedRows = crossed.Count };
            int ownedHires;
            crossing.CrossedHireRows.AddRange(CollectChargedHireRows(crossed, actions, out ownedHires));
            var labels = new List<string>(Math.Min(crossed.Count, 10));
            for (int i = 0; i < crossed.Count && i < 10; i++)
                labels.Add(crossed[i].Type + "@" + crossed[i].UT.ToString("R", CultureInfo.InvariantCulture));
            ParsekLog.Info(Tag,
                $"Clock-crossing reached committed-future rows: crossed={crossed.Count.ToString(CultureInfo.InvariantCulture)} " +
                $"[{string.Join(", ", labels.ToArray())}] " +
                $"cutoff={(utCutoff.HasValue ? utCutoff.Value.ToString("R", CultureInfo.InvariantCulture) : "null")} " +
                $"hires={crossing.CrossedHireRows.Count.ToString(CultureInfo.InvariantCulture)} " +
                $"ownedHiresSkipped={ownedHires.ToString(CultureInfo.InvariantCulture)}");
            return crossing;
        }

        /// <summary>
        /// Post-supersede tombstone refresh. The broad tombstone scope can remove
        /// career effects from the full ELS after the normal commit-time recalc has
        /// already run, so this path walks the ELS (tombstoned rows already out),
        /// bypasses live-tree deferral, and still enables an authoritative
        /// repeatable-record patch. The walk is cut at the live clock when committed
        /// rows lie past it (<see cref="DecideTombstoneWalkCutoff"/>), so the pools,
        /// world-firsts and subject science the stock patch writes are the career at
        /// now, never the committed future (REFLY-TOMBSTONE-WALK-PATCHES-THE-FUTURE:
        /// Durable Save #1 follows this walk). Tech-tree patching stays disabled unless
        /// the current tombstone pass retired a ScienceSpending row that may need a
        /// baseline-seeded unlock removed; its cutoff is separate and unchanged.
        /// </summary>
        internal static void RecalculateAndPatchAfterTombstones(
            IReadOnlyCollection<string> currentTombstonedScienceSpendingNodeIds)
        {
            bool patchTechTree = currentTombstonedScienceSpendingNodeIds != null &&
                currentTombstonedScienceSpendingNodeIds.Count > 0;
            FacilityStatePatcher.ForceDefaultFacilitiesForNextPatch(
                BuildTombstonedFacilityIdsForPatch());

            bool onLoad = ParsekScenario.IsOnLoadInProgress;
            bool rewindAdjust = RecordingStore.RewindUTAdjustmentPending;
            double clockUT = ParsekScenario.GetCurrentTimelineUTForLedgerRecalc();
            bool clockUsable = ShouldCommitWalkUseLiveClock(onLoad, rewindAdjust)
                && IsCurrentUtReadyForCutoff(clockUT);
            double? walkCutoff = DecideTombstoneWalkCutoff(
                clockUT, clockUsable, clockUsable && HasActionsAfterUT(clockUT));
            if (walkCutoff.HasValue)
            {
                ParsekLog.Info(Tag,
                    "Tombstone refresh walk cut at the clock: cutoffUT=" +
                    walkCutoff.Value.ToString("R", CultureInfo.InvariantCulture) +
                    " (committed rows lie past it and stay out of stock)");
            }
            else
            {
                ParsekLog.Verbose(Tag,
                    "Tombstone refresh walk: full replay (cutoffUT=null) - clockUsable=" + clockUsable +
                    " onLoadInProgress=" + onLoad + " rewindUTAdjustmentPending=" + rewindAdjust);
            }

            RecalculateAndPatchCore(
                utCutoff: walkCutoff,
                bypassPatchDeferral: true,
                authoritativeRepeatableRecordState: true,
                techPatchCutoff: patchTechTree ? double.MaxValue : (double?)null,
                excludeTombstonedTechFromBaseline: patchTechTree,
                suppressSuspiciousDrawdownWarnings: false,
                tombstonePath: true);
        }

        /// <summary>
        /// Pure: the cutoff of the post-tombstone refresh walk. The live clock when it is
        /// usable (not inside OnLoad, no rewind UT adjustment pending, positive) and committed
        /// rows lie past it; null (the full walk) otherwise, where nothing is ahead of the
        /// clock to leak or the clock cannot be trusted.
        /// </summary>
        internal static double? DecideTombstoneWalkCutoff(
            double clockUT, bool clockUsable, bool hasActionsAfterClock)
        {
            if (!clockUsable || !hasActionsAfterClock)
                return null;
            return clockUT;
        }

        private static void RecalculateAndPatchCore(
            double? utCutoff,
            bool bypassPatchDeferral,
            bool authoritativeRepeatableRecordState,
            double? techPatchCutoff,
            bool excludeTombstonedTechFromBaseline = false,
            bool suppressSuspiciousDrawdownWarnings = false,
            bool tombstonePath = false,
            double? deadlineClockUT = null,
            bool reFlyDiscard = false,
            string patchLeftToLoadWalkReason = null)
        {
            // A walk that starts while a live-event recalculation is held by the open batch
            // runs the held one first, so the batch never reorders walks.
            LiveRecalcBatch.DrainBeforeOtherWalk(RecalculateAndPatchForLiveTimelineEvent);
            DeferredLiveRecalc.NoteWalkStarted();
            var timing = new RecalculationTiming();
            lastRecalculationUnfinished = true;
            Initialize();

            // The rewind lead window (todo REWIND-LEAD-WINDOW-KSC-ACTIONS-LAND-IN-THE-FUTURE):
            // rows the loaded world already holds count as reached until the clock passes the
            // held-through UT, so a cutoff behind it rises to it. Every walk below (the pools,
            // the KSP state patches, the committed-future snapshot the clock crossings read)
            // then agrees with the loaded world. A full walk (null) is unaffected.
            utCutoff = ApplyHeldThroughFloorToCutoff(utCutoff, "walk");
            techPatchCutoff = ApplyHeldThroughFloorToCutoff(techPatchCutoff, "tech");
            deadlineClockUT = ApplyHeldThroughFloorToCutoff(deadlineClockUT, "deadline");

            PrepareRecalculationWalk();

            var actions = BuildRecalculationActions();
            LogRecalculationInputSummary(actions, utCutoff);
            timing.Mark(RecalculationPhase.Prepare);

            WalkLedgerAndReconcile(actions, utCutoff, deadlineClockUT, timing);

            // #466: a live or pending tree means KSP's mutable state may already include
            // uncommitted in-flight effects that the committed-only ledger cannot see yet.
            // Walking the committed ledger is still useful, but writing that partial state
            // back into KSP is destructive. Rewind-style cutoff walks remain authoritative.
            // A ledger held unreadable walks empty: patching KSP from that walk
            // would reset the career's pools to seed values, so no walk patches this session
            // (cutoff walks included).
            string patchDeferralReason;
            if (!string.IsNullOrEmpty(patchLeftToLoadWalkReason))
            {
                // A commit inside OnLoad: no write into KSP at all, not even the add-only
                // milestone mirror (its clock is not trusted there either); the load's own
                // walk at the loaded clock patches once.
                patchDeferralReason = LoadCommitPatchLeftReason;
                MarkLoadCommitPatchOwed(patchLeftToLoadWalkReason);
            }
            else
            {
                patchDeferralReason = ResolveRecalcPatchDeferralReason(bypassPatchDeferral);
                ClearLoadCommitPatchOwed(patchDeferralReason);
                if (!string.IsNullOrEmpty(patchDeferralReason))
                    ApplyDeferredPatchMilestoneReach(actions, utCutoff, patchDeferralReason);
                else
                    PatchKspFromRecalculatedWalk(
                        actions,
                        utCutoff,
                        authoritativeRepeatableRecordState,
                        techPatchCutoff,
                        excludeTombstonedTechFromBaseline,
                        suppressSuspiciousDrawdownWarnings,
                        tombstonePath,
                        deadlineClockUT,
                        reFlyDiscard);
            }
            lastPatchDeferred = !string.IsNullOrEmpty(patchDeferralReason);
            timing.Mark(RecalculationPhase.Patch);

            // #391 / cutoff-cache follow-up: rebuild committedScienceSubjects from
            // the full surviving ledger, not from the current-UT ScienceModule. Cutoff
            // walks intentionally leave the live module at the rewind/jump target, but
            // the persisted cache is a load-recovery source and must retain future
            // committed science rows that still survive in the ledger.
            // The cache is a load-recovery source persisted beside the events; an empty walk of a
            // held ledger must not overwrite it.
            if (!Ledger.IsHeldUnreadable)
                RebuildCommittedScienceFromSurvivingLedger(actions);
            timing.Mark(RecalculationPhase.Science);

            LogRecalculateAndPatchComplete(
                actions, utCutoff, patchDeferralReason, authoritativeRepeatableRecordState, timing);

            lastRecalculationUnfinished = false;
            LiveBookedRows.NoteWalkFinished(utCutoff, Ledger.StateVersion);
            LedgerTimelineSignal.OnTimelineDataChanged?.Invoke();
        }

        /// <summary>
        /// The steps of <see cref="RecalculateAndPatchCore"/> before the walk's action list
        /// is built: drop an older walk's pending strategy patch, seed the initial
        /// balances and the pre-ledger progress seed, fill unpopulated crew end states and read
        /// the crew of a called-off crash again.
        /// </summary>
        internal static void PrepareRecalculationWalk()
        {
            // A strategy patch still waiting for stock's strategy list belongs to an older
            // walk; this walk re-requests one if (and only if) it patches KSP state.
            StrategyStatePatcher.CancelPendingPatch("new-recalc");

            // Seed initial balances for career mode (per-resource, idempotent).
            // Baselines can represent legitimate zero science/rep values; once such
            // a seed exists it must not be upgraded later from future live state.
            SeedInitialResourceBalances();

            // For stock progress: capture (once per save) what the career had
            // achieved before the ledger began, and hand it to the milestones module for
            // this walk. Until it is captured PatchMilestones skips, so nothing is cleared.
            EnsurePreLedgerProgressSeed();
            milestonesModule.SetPreLedgerProgressSeed(Ledger.ProgressSeed);

            // For contracts: adopt (once per save) the contracts Active at install, before
            // this walk builds the active set the contract patch keeps. Until it runs the
            // patch removes no Active contract.
            EnsurePreLedgerContractAdoption(false, out _);
            // Per science subject, the same: what R&D held before the ledger began. Until it
            // is captured PatchPerSubjectScience skips, so no subject is written down.
            EnsurePreLedgerSubjectSeed();
            scienceModule.SetPreLedgerSubjectSeed(Ledger.SubjectSeed);
            // An uninstall gap the load detected: take over what the player did while Parsek
            // was uninstalled, dated at the reinstall, before this walk builds its action list
            // (design-uninstall-gap-takeover.md). A category not ready yet defers, and its
            // stock patch is skipped until it runs.
            EnsureUninstallGapTakeover(false);

            // A facility whose rows leave the walk goes back to its level at the install,
            // not level 1 (a career Parsek joined mid-way bought those levels outside the
            // ledger).
            ApplyFacilityInstallLevels();

            // End-state population safety net: catch recordings with unpopulated end states
            PopulateUnpopulatedCrewEndStates();

            // A predicted crash another ship called off in a flight that was dropped: every way to
            // drop a flight ends in a walk.
            RefreshMergedAwayCrashCrewRows("recalc");
        }

        /// <summary>
        /// The engine walk of <see cref="RecalculateAndPatchCore"/> and what must follow it
        /// before any KSP patch decision: the slot limits, the post-walk reconciliation
        /// and, for a cutoff walk, the crew reservations rebuilt from the full ledger. Its
        /// kerbals walks (up to three) share one reading of the recordings' crew.
        /// </summary>
        internal static void WalkLedgerAndReconcile(
            List<GameAction> actions, double? utCutoff, double? deadlineClockUT,
            RecalculationTiming timing = null)
        {
            if (kerbalsModule == null)
                WalkLedgerAndReconcileCore(actions, utCutoff, deadlineClockUT, timing);
            else
                kerbalsModule.ShareCrewNames(
                    () => WalkLedgerAndReconcileCore(actions, utCutoff, deadlineClockUT, timing));
        }

        private static void WalkLedgerAndReconcileCore(
            List<GameAction> actions, double? utCutoff, double? deadlineClockUT,
            RecalculationTiming timing)
        {
            RunWalkWithRowLinesGated(actions == null ? 0 : actions.Count, () =>
                WalkLedgerAndReconcileRows(actions, utCutoff, deadlineClockUT, timing));
        }

        /// <summary>The head of the line a walk with its row lines off prints; the offline
        /// ledger audit reads it (<c>ledgeraudit.LIT_ROWS_OFF</c>).</summary>
        internal const string WalkRowLinesOffPrefix = "Ledger walk row lines off (ledgerTracing=False): rows=";

        /// <summary>
        /// Runs one ledger walk with its Verbose lines off unless <c>ledgerTracing</c> is on
        /// (todo LEDGER-WALK-LINES-STALL-THE-MERGE): a walk prints one to three lines for each
        /// row of the whole career, about 22 us each, and that was more than half of what a
        /// recalculation cost. Info, Warn and Error lines still write, and so do the caller's
        /// own lines around the walk (input summary, patch lines, the closing timing line).
        /// </summary>
        internal static void RunWalkWithRowLinesGated(int rows, Action walk)
        {
            if (LedgerTrace.IsEnabled)
            {
                walk();
                return;
            }
            using (ParsekLog.VerboseQuietScope())
                walk();
            ParsekLog.Verbose(Tag, WalkRowLinesOffPrefix + rows.ToString(CultureInfo.InvariantCulture));
        }

        private static void WalkLedgerAndReconcileRows(
            List<GameAction> actions, double? utCutoff, double? deadlineClockUT,
            RecalculationTiming timing)
        {
            // A cutoff engine walk sees only the rows up to the cutoff; the kerbals module's
            // authoritative walk is RecomputeAfterCutoffWalk below, so this one records no
            // release / re-reserve transitions.
            if (utCutoff.HasValue && kerbalsModule != null)
                kerbalsModule.MarkNextWalkProvisional();
            RecalculationEngine.Recalculate(moduleSet, actions, utCutoff, deadlineClockUT, timing);
            timing?.Mark(RecalculationPhase.Walk);

            // FacilitiesModule is dispatched after contracts/strategies, so a
            // facility upgrade's final slot limit is only known after the walk.
            // Refresh now so callers that perform a single recalc after warp exit
            // or a time jump expose the final Mission Control/Admin availability.
            UpdateSlotLimitsFromFacilities();

            // #440 Phase E2: post-walk reconciliation for strategy-transformed
            // and curve-applied reward types. Runs once per walk, log-only,
            // after derived fields (Transformed*Reward/EffectiveRep/
            // EffectiveScience) are populated and before the later KSP patch/defer
            // branch decides whether this walk mutates live game state.
            ReconcilePostWalk(GameStateStore.Events, actions, utCutoff,
                ReadPendingScienceCreditForPostWalk);
            timing?.Mark(RecalculationPhase.Reconcile);

            // Cutoff walks intentionally keep resources/career state at the rewind
            // or jump target. Crew reservations are different: committed future
            // recordings still own their crew until recovery/death, so rebuild the
            // crew module from the full effective ledger after the cutoff walk.
            // Roster mutation still happens below through the existing patch gate.
            if (utCutoff.HasValue)
                CrewReservationManager.RecomputeAfterCutoffWalk(utCutoff.Value);
            timing?.Mark(RecalculationPhase.Crew);
        }

        /// <summary>True while the game does not show the ledger's walk: a patch was put off, or
        /// would be now.</summary>
        internal static bool IsKspPatchWaiting => lastPatchDeferred || GetKspPatchDeferralReason() != null;

        /// <summary>
        /// Why <see cref="RecalculateAndPatchCore"/> must not patch KSP state from this walk,
        /// or null when it may: a held unreadable ledger (logged, rate limited),
        /// else, unless the caller bypasses deferral, a live or pending tree.
        /// </summary>
        internal static string ResolveRecalcPatchDeferralReason(bool bypassPatchDeferral)
        {
            string patchDeferralReason = Ledger.IsHeldUnreadable
                ? HeldLedgerPatchDeferralReason
                : bypassPatchDeferral
                    ? null
                    : GetKspPatchDeferralReason();
            if (Ledger.IsHeldUnreadable)
                ParsekLog.InfoRateLimited(Tag, "held-ledger-patch-skipped",
                    "RecalculateAndPatch: KSP state patch skipped (" + HeldLedgerPatchDeferralReason +
                    "); funds, science, reputation, tech, contracts, facilities and strategies keep the save's values");
            return patchDeferralReason;
        }

        /// <summary>
        /// The deferred side of <see cref="RecalculateAndPatchCore"/>: log the reason and
        /// mark, add-only, the world-firsts the committed timeline credits at or before the
        /// clock, so stock does not pay them again while the patch waits.
        /// </summary>
        internal static void ApplyDeferredPatchMilestoneReach(
            List<GameAction> actions, double? utCutoff, string patchDeferralReason)
        {
            ParsekLog.Verbose(Tag,
                $"RecalculateAndPatch: deferred KSP state patch ({patchDeferralReason})");
            // The milestone patch is held back with the rest, but a world-first the
            // committed timeline credits at or before the clock must not stay payable in
            // stock meanwhile (WORLD-FIRST-REEARNED-AFTER-REWIND-PAID-AGAIN). Add-only:
            // it never clears progress the live flight earned.
            CommittedMilestoneReach.Apply(actions,
                CommittedMilestoneReach.ResolveClockUT(utCutoff,
                    ParsekScenario.IsOnLoadInProgress,
                    RecordingStore.RewindUTAdjustmentPending,
                    ParsekScenario.GetCurrentTimelineUTForLedgerRecalc),
                "deferred-patch");
        }

        /// <summary>
        /// The patching side of <see cref="RecalculateAndPatchCore"/>: clear the subject
        /// science mirror, decide the drawdown guard's authoritative reduction, apply the
        /// walk to KSP under this walk's clock crossing, and capture the committed-future
        /// snapshot.
        /// </summary>
        internal static void PatchKspFromRecalculatedWalk(
            List<GameAction> actions,
            double? utCutoff,
            bool authoritativeRepeatableRecordState,
            double? techPatchCutoff,
            bool excludeTombstonedTechFromBaseline,
            bool suppressSuspiciousDrawdownWarnings,
            bool tombstonePath,
            double? deadlineClockUT,
            bool reFlyDiscard)
        {
            // The walk's module is authoritative at this patch's clock; the subject
            // science mirror bridges only a deferred stretch (design 3.15 step 5).
            CommittedMilestoneReach.ClearSubjectScienceMirror("patch-not-deferred");

            // Drawdown-guard plan §3.2: compute the authoritative-reduction signal once
            // here (Core has access to RewindContext + ParsekScenario.Instance) and pass
            // it down to the patch methods, which read the per-resource running balance
            // from the module they already hold. Kept separate from
            // suppressSuspiciousDrawdownWarnings (that flag only silences the legacy 10%
            // WARN; this flag authorizes the clamp bypass).
            bool authoritativeReduction = IsAuthoritativeReduction(
                RewindContext.IsRewinding,
                ParsekScenario.Instance?.ActiveReFlySessionMarker != null,
                ParsekScenario.Instance?.ActiveMergeJournal != null,
                tombstonePath,
                RewindContext.RewindResourceAdjustmentInProgress,
                reFlyDiscard);
            ParsekLog.Verbose(Tag,
                "RecalculateAndPatch: drawdown-guard authoritativeReduction=" +
                authoritativeReduction +
                $" (rewinding={RewindContext.IsRewinding}, " +
                $"reFlyMarker={ParsekScenario.Instance?.ActiveReFlySessionMarker != null}, " +
                $"mergeJournal={ParsekScenario.Instance?.ActiveMergeJournal != null}, " +
                $"tombstone={tombstonePath}, " +
                $"rewindResAdjust={RewindContext.RewindResourceAdjustmentInProgress}, " +
                $"reFlyDiscard={reFlyDiscard})");

            KspStatePatcher.ClockCrossing clockCrossing =
                clockAdvanceRecalcInProgress
                    ? ComputeClockCrossing(actions, utCutoff)
                    : null;
            var previousCrossing = KspStatePatcher.ActiveClockCrossing;
            KspStatePatcher.ActiveClockCrossing = clockCrossing;
            try
            {
                ApplyRecalculatedStateToKsp(
                    actions,
                    utCutoff,
                    authoritativeRepeatableRecordState,
                    techPatchCutoff,
                    excludeTombstonedTechFromBaseline,
                    suppressSuspiciousDrawdownWarnings,
                    authoritativeReduction,
                    deadlineClockUT);
            }
            finally
            {
                KspStatePatcher.ActiveClockCrossing = previousCrossing;
            }
            CaptureCommittedFutureSnapshot(actions, utCutoff);
        }

        /// <summary>
        /// The closing line of <see cref="RecalculateAndPatchCore"/>, printed only when the
        /// walk's shape (row count, cutoff, deferral, repeatable-record mode) changed. Ends
        /// with how long the recalculation took, by phase, when <paramref name="timing"/> is given.
        /// </summary>
        internal static void LogRecalculateAndPatchComplete(
            List<GameAction> actions, double? utCutoff, string patchDeferralReason,
            bool authoritativeRepeatableRecordState, RecalculationTiming timing = null)
        {
            string completeStateKey = string.Format(
                CultureInfo.InvariantCulture,
                "actions={0}|cutoff={1}|deferred={2}|repeatable={3}",
                actions.Count,
                utCutoff.HasValue ? utCutoff.Value.ToString("R", CultureInfo.InvariantCulture) : "null",
                string.IsNullOrEmpty(patchDeferralReason) ? "none" : patchDeferralReason,
                authoritativeRepeatableRecordState ? "authoritative" : "preserve-live");
            ParsekLog.VerboseOnChange(Tag,
                "recalculate-and-patch-complete",
                completeStateKey,
                $"RecalculateAndPatch complete: {actions.Count} actions walked" + timing?.Describe());
        }

        /// <summary>
        /// <see cref="LedgerHeldWindow.ResolveLedgerCutoffUT"/> for one of the walk's clocks,
        /// logging a raise. Recalculations are event-driven (a spend, a commit, a crossed row,
        /// a load), never per frame, so one Verbose line per raise is bounded.
        /// </summary>
        private static double? ApplyHeldThroughFloorToCutoff(double? cutoffUT, string which)
        {
            double? floored = LedgerHeldWindow.ResolveLedgerCutoffUT(cutoffUT);
            if (cutoffUT.HasValue && floored.HasValue && floored.Value != cutoffUT.Value)
            {
                ParsekLog.Verbose(Tag,
                    "RecalculateAndPatch: " + which + " cutoff " +
                    cutoffUT.Value.ToString("R", CultureInfo.InvariantCulture) + " raised to the ledger held-through UT " +
                    floored.Value.ToString("R", CultureInfo.InvariantCulture) +
                    " (rows up to it are in the loaded world)");
            }
            return floored;
        }

        private static List<GameAction> BuildRecalculationActions()
        {
            // Phase 9 of Rewind-to-Staging (design §3.2): route the walk input
            // through the Effective Ledger Set so any tombstoned action is
            // excluded. Tombstones are the only filter — the recording-level
            // filter (v0.4) was explicitly dropped in v0.5's narrow-supersede
            // design, and ComputeELS implements exactly that rule. Pre-Phase-9
            // behavior (Ledger.Actions raw) matches the Phase 9 output on a
            // save with no tombstones (trivially), so this is a drop-in for
            // existing behavior plus the new tombstone filter.
            //
            // A ModProgress row stays out: no module reads it, and a future one would move the
            // walk's last row past open contract deadlines while HasActionsAfterUT, which passes
            // it over, asks for no cutoff.
            var actions = new List<GameAction>(EffectiveState.ComputeELS());
            actions.RemoveAll(ModProgressRows.IsModProgressRow);
            return actions;
        }

        private static void LogRecalculationInputSummary(
            List<GameAction> actions,
            double? utCutoff)
        {
            // Count how many actions survive the cutoff filter for the log summary.
            // Matches the filter in RecalculationEngine.Recalculate (seeds always pass).
            int actionsAfterCutoff = actions.Count;
            if (utCutoff.HasValue)
            {
                double cutoff = utCutoff.Value;
                actionsAfterCutoff = 0;
                for (int i = 0; i < actions.Count; i++)
                {
                    var a = actions[i];
                    if (a == null) continue;
                    if (RecalculationEngine.IsSeedType(a.Type) || a.UT <= cutoff)
                        actionsAfterCutoff++;
                }
            }

            string cutoffLabel = utCutoff.HasValue
                ? utCutoff.Value.ToString("R", CultureInfo.InvariantCulture)
                : "null";
            string stateKey = string.Format(
                CultureInfo.InvariantCulture,
                "total={0}|after={1}|cutoff={2}",
                actions.Count,
                actionsAfterCutoff,
                cutoffLabel);
            string message =
                $"RecalculateAndPatch: actionsTotal={actions.Count}, " +
                $"actionsAfterCutoff={actionsAfterCutoff}, cutoffUT={cutoffLabel}";
            if (utCutoff.HasValue)
            {
                ParsekLog.Verbose(Tag, message);
            }
            else
            {
                ParsekLog.VerboseOnChange(Tag,
                    "recalculate-and-patch-input",
                    stateKey,
                    message);
            }
        }

        private static void ApplyRecalculatedStateToKsp(
            List<GameAction> actions,
            double? utCutoff,
            bool authoritativeRepeatableRecordState,
            double? techPatchCutoff,
            bool excludeTombstonedTechFromBaseline,
            bool suppressSuspiciousDrawdownWarnings,
            bool authoritativeReduction,
            double? deadlineClockUT)
        {
            // LedgerTrace Tier-A: open the recalc burst so every trace line emitted by
            // the Patch* sites below shares one grep-sliceable recalcSeq. No-op when the
            // tracer is off. This is the single recalc-scoped lifecycle call; the
            // patch-deferral gate returns BEFORE this method, so a deferred recalc opens
            // no burst and emits nothing.
            LedgerTrace.BeginRecalc();

            // Every step below runs through KspStatePatcher.RunPatchStep: a step that throws is
            // logged with its name and the next step still runs, so a mid-patch exception never
            // leaves the rest of stock unpatched (roster, pools, facilities, milestones,
            // contracts, strategies, hires, rescues, dismissals).
            var failedSteps = new List<string>();

            // KSP state mutations (PostWalk already called by engine). Repeatable
            // Records* nodes only rebuild strictly from ledger-backed thresholds on
            // rewind-style cutoff walks; normal same-branch recalculations preserve the
            // live in-tier best value because that finer-grained partial progress is not
            // persisted in the ledger.
            KspStatePatcher.RunPatchStep(Tag, "roster", failedSteps,
                () => kerbalsModule.ApplyToRoster(HighLogic.CurrentGame?.CrewRoster));
            // #559: tech-tree patching is gated on a supplied cutoff, NOT on being a rewind.
            // Live unlocks that happened after the latest captured baseline are not replayed
            // by any ledger action, so a cutoff-less (techPatchCutoff == null) patch would
            // clobber them — hence the gate. But the gate is `techPatchCutoff.HasValue`, and
            // THREE families supply one, only the first of which is time travel:
            //   * RecalculateAndPatch(utCutoff)                  — the rewind paths;
            //   * RecalculateAndPatchAfterTombstones             — post-supersede refresh,
            //     and only when the pass retired a ScienceSpending row;
            //   * RecalculateAndPatchForCurrentTimelineUT        — ORDINARY CAREER PLAY. It
            //     passes techPatchCutoff unconditionally and is reached from ksp-load,
            //     ksc-spending, strategy-conversion, ksc-science, recovery-kerbal-xp,
            //     vessel-rollout, vessel-recovery, the KSC ledger cursor, and every
            //     live-timeline event whose committed timeline extends into the future.
            // Do not restate "rewind-only" here: an earlier reader trusted that wording and
            // mis-scoped a live defect (UNAFFORDABLE-SCIENCE-SPENDING-SILENTLY-RE-LOCKS-A-TECH-NODE)
            // to time travel. The null branch no-ops through PatchTechTree's null-target guard
            // and runs the ADD-ONLY committed-unlock pass instead, capped at the live clock:
            // the KSC ledger cursor takes a cutoff-less walk when the clock passes the LAST
            // committed row, and a ScienceSpending row there must still reach stock
            // (KspStatePatcher.PlanCommittedTechUnlocksForPatch).
            HashSet<string> targetTechIds = null;
            double? techBaselineUt = null;
            HashSet<string> baselineTechExclusions = null;
            Dictionary<string, KspStatePatcher.UnaffordableUnlockDrop> unaffordableTechDrops = null;
            List<string> committedTechUnlockIds = null;
            double? committedTechUnlockLiveUt = null;
            HashSet<string> ledgerNamedTechIds = null;
            // Planning only (no stock write); a throw drops the whole plan, which PatchTechTree's
            // null-target guard reads as no tech patch.
            bool techPlanned = KspStatePatcher.RunPatchStep(Tag, "tech-plan", failedSteps, () =>
            {
                if (techPatchCutoff.HasValue)
                {
                    if (excludeTombstonedTechFromBaseline)
                        baselineTechExclusions = BuildTombstonedScienceSpendingNodeIds();

                    targetTechIds = KspStatePatcher.BuildTargetTechIdsForPatch(
                        GameStateStore.Baselines,
                        actions,
                        techPatchCutoff,
                        baselineTechExclusions,
                        out unaffordableTechDrops);
                    techBaselineUt = KspStatePatcher.GetSelectedTechBaselineUt(
                        GameStateStore.Baselines,
                        techPatchCutoff);
                    // A node researched in the loaded save that no row of any state names
                    // was researched outside the ledger (an uninstall gap): PatchTechTree
                    // keeps it instead of re-locking it (KspStatePatcher.ResolveTechRelockOutcome).
                    ledgerNamedTechIds = KspStatePatcher.BuildLedgerNamedTechIds(Ledger.Actions);
                    ParsekLog.Verbose(Tag,
                        "RecalculateAndPatch: tech-tree patch enabled " +
                        $"(walkCutoff={(utCutoff.HasValue ? utCutoff.Value.ToString("R", System.Globalization.CultureInfo.InvariantCulture) : "null")}, " +
                        $"techCutoff={techPatchCutoff.Value.ToString("R", System.Globalization.CultureInfo.InvariantCulture)}, " +
                        $"baselineUt={(techBaselineUt.HasValue ? techBaselineUt.Value.ToString("R", System.Globalization.CultureInfo.InvariantCulture) : "null")}, " +
                        $"baselineTechExclusions={(baselineTechExclusions == null ? "0" : baselineTechExclusions.Count.ToString(System.Globalization.CultureInfo.InvariantCulture))}, " +
                        $"targetCount={(targetTechIds == null ? "null" : targetTechIds.Count.ToString(System.Globalization.CultureInfo.InvariantCulture))}, " +
                        $"unaffordableTechDrops={(unaffordableTechDrops == null ? "null" : unaffordableTechDrops.Count.ToString(System.Globalization.CultureInfo.InvariantCulture))})");
                }
                else
                {
                    double liveUT = CommittedFutureIndexCache.CurrentUT();
                    committedTechUnlockIds = KspStatePatcher.PlanCommittedTechUnlocksForPatch(
                        actions,
                        techPatchCutoff,
                        liveUT,
                        RecordingStore.RewindUTAdjustmentPending,
                        out string unlockSkipReason);
                    if (committedTechUnlockIds != null)
                        committedTechUnlockLiveUt = liveUT;
                    ParsekLog.Verbose(Tag,
                        "RecalculateAndPatch: no cutoff supplied — skipping tech-tree patch to preserve live unlocks; " +
                        (committedTechUnlockIds == null
                            ? $"committed tech unlocks skipped (reason={unlockSkipReason}, " +
                              $"liveUT={liveUT.ToString("R", CultureInfo.InvariantCulture)})"
                            : $"committed tech unlocks add-only at liveUT={liveUT.ToString("R", CultureInfo.InvariantCulture)} " +
                              $"(count={committedTechUnlockIds.Count.ToString(CultureInfo.InvariantCulture)}, " +
                              $"ids=[{KspStatePatcher.ComposeBoundedIdentitySample(committedTechUnlockIds, 10)}])"));
                }
            });
            if (!techPlanned)
            {
                targetTechIds = null;
                techBaselineUt = null;
                unaffordableTechDrops = null;
                committedTechUnlockIds = null;
                committedTechUnlockLiveUt = null;
            }

            // Committed hires whose funds row the stock pool reference still counts as not
            // applied: the ones this pass's funds patch applies are made below.
            List<GameAction> unappliedHireRows = new List<GameAction>();
            KspStatePatcher.RunPatchStep(Tag, "hire-plan", failedSteps,
                () => unappliedHireRows = CollectHireRowsNotAppliedByFunds(StockPoolReference.Funds, actions));

            KspStatePatcher.RunPatchStep(Tag, "patch-all", failedSteps, () =>
                KspStatePatcher.PatchAll(scienceModule, fundsModule, reputationModule,
                    milestonesModule, facilitiesModule, contractsModule,
                    targetTechIds,
                    authoritativeRepeatableRecordState: authoritativeRepeatableRecordState,
                    techUtCutoff: techPatchCutoff,
                    techBaselineUt: techBaselineUt,
                    suppressSuspiciousDrawdownWarnings: suppressSuspiciousDrawdownWarnings,
                    authoritativeReduction: authoritativeReduction,
                    unaffordableTechDrops: unaffordableTechDrops,
                    strategies: strategiesModule,
                    partPurchaseActions: actions,
                    walkUtCutoff: utCutoff,
                    committedTechUnlockIds: committedTechUnlockIds,
                    committedTechUnlockLiveUt: committedTechUnlockLiveUt,
                    deadlineClockUT: deadlineClockUT,
                    ledgerNamedTechIds: ledgerNamedTechIds));

            // A hire the clock reached was never made in stock (the load put the kerbal back
            // among the applicants); make it now, uncharged, in the pass whose funds patch
            // takes its cost. A skipped funds patch leaves the hire and its charge both unmade
            // until a later pass applies the row, crossing or not.
            KspStatePatcher.RunPatchStep(Tag, "hires", failedSteps, () =>
            {
                var crossing = KspStatePatcher.ActiveClockCrossing;
                List<GameAction> hiresToMake = ResolveCommittedHiresToMake(
                    crossing, unappliedHireRows, StockPoolReference.Funds);
                if (crossing != null && crossing.CrossedHireRows.Count > 0 && !crossing.FundsApplied)
                {
                    ParsekLog.Warn(Tag,
                        $"Clock-crossing hire(s) not made: the funds patch did not apply the reached rows " +
                        $"({(crossing.NoFundsPool ? "no funds pool" : "skipped; the pass whose funds patch applies them makes them")}); " +
                        $"kerbals=[{string.Join(", ", KerbalsModule.ReachedHireNames(crossing.CrossedHireRows).ToArray())}]");
                }
                if (hiresToMake.Count > 0)
                {
                    KerbalsModule.PromoteReachedCommittedHires(
                        HighLogic.CurrentGame?.CrewRoster, hiresToMake);
                }
            });

            // A rescue whose rescue flight the clock has seen end (todo
            // REWOUND-RESCUE-KERBAL-NEVER-JOINS-ROSTER): a load back in time left the rescued
            // kerbal Unowned (or off the roster); make him crew where the flight left him, once.
            KspStatePatcher.RunPatchStep(Tag, "rescues", failedSteps,
                () => ApplyReachedCommittedRescues(actions, kerbalsModule));

            // A dismissal the clock reached (design section 9.12.1): a load back in time put
            // the kerbal back on the crew list; make him an applicant again, once. After the
            // hires, so a hire and a later dismissal both reached in one pass end with him
            // dismissed.
            KspStatePatcher.RunPatchStep(Tag, "dismissals", failedSteps,
                () => ApplyReachedCommittedDismissals(actions, kerbalsModule));

            // A tourist whose contract ended while his flight still held him (a tour cancelled in
            // flight) leaves once the flight is over; the contract patch above sends the others home.
            KspStatePatcher.RunPatchStep(Tag, "tour-departures", failedSteps,
                () => DepartTouredPassengers(kerbalsModule));

            // LedgerTrace Tier-A: emit ONE structural snapshot per recalc, here (after
            // PatchAll), never inside a Patch* (that would emit 7x). Built from data
            // already in hand: module getters for the three pools, the facilities
            // collection for a compact name:level list, the local targetTechIds set, the
            // active-contract count, the techPatchCutoff, and authoritativeReduction. We
            // read module getters / locals, never Ledger.Actions or
            // RecordingStore.CommittedRecordings directly (ERS/ELS routing rule).
            if (LedgerTrace.IsEnabled)
            {
                // cutoff = the walk cutoff (utCutoff), the UT this recalc was scoped to
                // (null on a live walk); NOT techPatchCutoff, which is the narrower
                // tech-tree-patch-only cutoff.
                KspStatePatcher.RunPatchStep(Tag, "trace-snapshot", failedSteps,
                    () => LedgerTrace.EmitStructural(BuildLedgerStructuralSnapshot(
                        targetTechIds, utCutoff, authoritativeReduction)));
            }

            if (failedSteps.Count > 0)
                ParsekLog.Warn(Tag,
                    $"RecalculateAndPatch: {failedSteps.Count.ToString(CultureInfo.InvariantCulture)} stock patch step(s) " +
                    $"failed: [{string.Join(", ", failedSteps.ToArray())}]; every other step was applied");
        }

        /// <summary>
        /// The live half of the tour departures, under the dismissal pass's skips
        /// (<see cref="TryResolveRosterPassNow"/>).
        /// </summary>
        private static void DepartTouredPassengers(KerbalsModule kerbals)
        {
            if (kerbals != null && TryResolveRosterPassNow(kerbals.WalkClockUT, LedgerHeldWindow.HeldThroughUT,
                    RecordingStore.RewindUTAdjustmentPending, out _, out _))
                kerbals.DepartTouredPassengers(HighLogic.CurrentGame?.CrewRoster,
                    KspStatePatcher.ReadTouristsWhoseTourIsOver, KspStatePatcher.ReadCrewAboardAnyVessel);
        }

        /// <summary>
        /// The live half of the dismissal pass: plans against the kerbal walk's clock (raised to
        /// the held-through UT), takes each named stand-in off the roster and puts every other
        /// named kerbal back among the applicants.
        /// </summary>
        private static void ApplyReachedCommittedDismissals(
            IReadOnlyList<GameAction> actions, KerbalsModule kerbals)
        {
            if (!HasDismissalRow(actions))
                return;
            double clockUT = kerbals != null ? kerbals.WalkClockUT : double.NaN;
            string skipReason;
            List<string> names = PlanReachedCommittedDismissals(
                actions, IsCommittedRowRecording, clockUT, LedgerHeldWindow.HeldThroughUT,
                RecordingStore.RewindUTAdjustmentPending, out skipReason);
            if (names == null)
            {
                ParsekLog.VerboseOnChange(Tag, "dismissal-pass-skip", skipReason,
                    "Committed dismissals not applied this pass: reason=" + skipReason +
                    " walkClockUT=" + clockUT.ToString("R", CultureInfo.InvariantCulture));
                return;
            }
            KerbalRoster roster = HighLogic.CurrentGame?.CrewRoster;
            kerbals?.RemoveDismissedStandIns(roster, names);
            if (names.Count > 0)
                KerbalsModule.ApplyReachedCommittedDismissals(roster, names);
        }

        private static bool HasDismissalRow(IReadOnlyList<GameAction> actions)
        {
            return HasRowOfType(actions, GameActionType.KerbalDismissal);
        }

        private static bool HasRowOfType(IReadOnlyList<GameAction> actions, GameActionType type)
        {
            if (actions == null) return false;
            for (int i = 0; i < actions.Count; i++)
                if (actions[i] != null && actions[i].Type == type)
                    return true;
            return false;
        }

        /// <summary>
        /// The live half of the reached-rescue pass: plans against the kerbal walk's clock
        /// (raised to the held-through UT), the dismissal pass's clock, reading each rescue
        /// flight's end off the effective recordings, and makes each named kerbal crew.
        /// </summary>
        private static void ApplyReachedCommittedRescues(
            IReadOnlyList<GameAction> actions, KerbalsModule kerbals)
        {
            if (!HasRowOfType(actions, GameActionType.KerbalRescue))
                return;
            double clockUT = kerbals != null ? kerbals.WalkClockUT : double.NaN;
            string skipReason;
            List<KerbalsModule.RescueToMake> rescues = PlanReachedCommittedRescues(
                actions, IsCommittedRowRecording, EffectiveRescueFlightInfo(),
                clockUT, LedgerHeldWindow.HeldThroughUT,
                RecordingStore.RewindUTAdjustmentPending, out skipReason);
            if (rescues == null)
            {
                ParsekLog.VerboseOnChange(Tag, "rescue-pass-skip", skipReason,
                    "Committed rescues not applied this pass: reason=" + skipReason +
                    " walkClockUT=" + clockUT.ToString("R", CultureInfo.InvariantCulture));
                return;
            }
            if (rescues.Count > 0)
                KerbalsModule.PromoteReachedCommittedRescues(
                    HighLogic.CurrentGame?.CrewRoster, rescues, KspStatePatcher.ReadCrewAboardAnyVessel);
        }

        /// <summary>The tree and end of every effective recording, by id.</summary>
        private static Func<string, RescueFlightRecordingInfo?> EffectiveRescueFlightInfo()
        {
            var infoById = new Dictionary<string, RescueFlightRecordingInfo>(StringComparer.Ordinal);
            var ers = EffectiveState.ComputeERS();
            if (ers != null)
            {
                for (int i = 0; i < ers.Count; i++)
                {
                    Recording rec = ers[i];
                    if (rec == null || string.IsNullOrEmpty(rec.RecordingId)) continue;
                    infoById[rec.RecordingId] = new RescueFlightRecordingInfo(rec.TreeId, rec.EndUT);
                }
            }
            return id =>
            {
                RescueFlightRecordingInfo info;
                return id != null && infoById.TryGetValue(id, out info)
                    ? info : (RescueFlightRecordingInfo?)null;
            };
        }

        /// <summary>
        /// What the reached-rescue pass reads of a recording: its tree and its end. A rescued
        /// kerbal's rescue flight is the tree of the recording his rescue row is tagged to.
        /// </summary>
        internal struct RescueFlightRecordingInfo
        {
            public string TreeId;
            public double EndUT;

            public RescueFlightRecordingInfo(string treeId, double endUT)
            {
                TreeId = treeId;
                EndUT = endUT;
            }
        }

        /// <summary>A row counts as committed when it has no recording (a Space Center row) or
        /// its recording is in the effective recording set.</summary>
        private static bool IsCommittedRowRecording(string recordingId)
        {
            if (string.IsNullOrEmpty(recordingId)) return true;
            var ers = EffectiveState.ComputeERS();
            if (ers == null) return false;
            for (int i = 0; i < ers.Count; i++)
                if (ers[i] != null && string.Equals(ers[i].RecordingId, recordingId, StringComparison.Ordinal))
                    return true;
            return false;
        }

        /// <summary>
        /// Pure: the dismissal pass's plan, or null when it must not run (a rewind's UT
        /// adjustment is pending, or the clock is not a usable UT; <paramref name="skipReason"/>
        /// says which). The ledger's now is <paramref name="clockUT"/> raised to
        /// <paramref name="heldThroughUT"/> (<see cref="LedgerHeldWindow.ApplyHeldFloor"/>).
        /// </summary>
        internal static List<string> PlanReachedCommittedDismissals(
            IReadOnlyList<GameAction> actions, Func<string, bool> isCommittedRecording,
            double clockUT, double heldThroughUT, bool rewindUtAdjustmentPending, out string skipReason)
        {
            double nowUT;
            if (!TryResolveRosterPassNow(clockUT, heldThroughUT, rewindUtAdjustmentPending,
                    out nowUT, out skipReason))
                return null;
            return ResolveCommittedDismissalsToMake(actions, isCommittedRecording, nowUT);
        }

        /// <summary>
        /// Pure: the reached-rescue pass's plan, under the dismissal pass's skips and clock
        /// (<see cref="PlanReachedCommittedDismissals"/>), or null when it must not run.
        /// </summary>
        internal static List<KerbalsModule.RescueToMake> PlanReachedCommittedRescues(
            IReadOnlyList<GameAction> actions, Func<string, bool> isCommittedRecording,
            Func<string, RescueFlightRecordingInfo?> recordingInfo,
            double clockUT, double heldThroughUT, bool rewindUtAdjustmentPending, out string skipReason)
        {
            double nowUT;
            if (!TryResolveRosterPassNow(clockUT, heldThroughUT, rewindUtAdjustmentPending,
                    out nowUT, out skipReason))
                return null;
            return ResolveCommittedRescuesToMake(actions, isCommittedRecording, recordingInfo, nowUT);
        }

        /// <summary>
        /// Pure: the ledger's now for a roster pass (<paramref name="clockUT"/> raised to
        /// <paramref name="heldThroughUT"/>), or false with the skip reason while a rewind's
        /// UT adjustment is pending or the clock is not a usable UT.
        /// </summary>
        private static bool TryResolveRosterPassNow(
            double clockUT, double heldThroughUT, bool rewindUtAdjustmentPending,
            out double nowUT, out string skipReason)
        {
            nowUT = double.NaN;
            if (rewindUtAdjustmentPending)
            {
                skipReason = DismissalSkipRewindPending;
                return false;
            }
            if (double.IsNaN(clockUT) || double.IsInfinity(clockUT) || !IsCurrentUtReadyForCutoff(clockUT))
            {
                skipReason = DismissalSkipClockNotReady;
                return false;
            }
            skipReason = null;
            nowUT = LedgerHeldWindow.ApplyHeldFloor(clockUT, heldThroughUT);
            return true;
        }

        /// <summary>
        /// Pure: the kerbals the dismissal pass puts back among the applicants at
        /// <paramref name="nowUT"/>. Per kerbal name, the latest committed roster row at or
        /// before now (walk order) decides: a <see cref="GameActionType.KerbalDismissal"/>
        /// names him; a row that puts a kerbal of that name on the roster
        /// (<see cref="KerbalsModule.TryGetRosterCreatedKerbalName"/>: a hire, a rescue, a
        /// stand-in) does not. Stock reuses names: a dismissed applicant can expire and the
        /// name go to a later rescued kerbal or stand-in, who must not be demoted. A row tagged to a recording outside the committed set
        /// (<paramref name="isCommittedRecording"/>; null treats every tagged row as not
        /// committed) is not counted. Ordered by kerbal name, without repeats.
        /// </summary>
        internal static List<string> ResolveCommittedDismissalsToMake(
            IReadOnlyList<GameAction> actions, Func<string, bool> isCommittedRecording, double nowUT)
        {
            return NamesWhoseLatestRowIs(
                CollectLatestReachedRosterRows(actions, isCommittedRecording, nowUT),
                GameActionType.KerbalDismissal);
        }

        /// <summary>
        /// Pure: the kerbals the reached-rescue pass makes crew at <paramref name="nowUT"/>
        /// (todo REWOUND-RESCUE-KERBAL-NEVER-JOINS-ROSTER). Per kerbal name, the latest
        /// committed roster row at or before now (walk order; the rows
        /// <see cref="ResolveCommittedDismissalsToMake"/> reads) decides: a
        /// <see cref="GameActionType.KerbalRescue"/> names him, once the flight that rescued
        /// him has ended (<see cref="ResolveRescueFlightEndUT"/> at or before now). Until then
        /// his fate is sealed on the committed timeline: he stays as the load left him
        /// (Unowned, or off the roster) and his hold demands no stand-in
        /// (<see cref="KerbalsModule.IsRescueFlightHold"/>). A later dismissal hides the rescue:
        /// a dismissed applicant can expire off the roster and stock can give his name to a
        /// new Unowned contract kerbal, who must never be made crew. A later hire or stand-in
        /// of the name hides it too. Committed as in
        /// <see cref="ResolveCommittedDismissalsToMake"/>. A null
        /// <paramref name="recordingInfo"/> reads every flight as ending at its rescue row.
        /// Ordered by kerbal name, without repeats.
        /// </summary>
        internal static List<KerbalsModule.RescueToMake> ResolveCommittedRescuesToMake(
            IReadOnlyList<GameAction> actions, Func<string, bool> isCommittedRecording,
            Func<string, RescueFlightRecordingInfo?> recordingInfo, double nowUT)
        {
            var result = new List<KerbalsModule.RescueToMake>();
            Dictionary<string, GameAction> latest =
                CollectLatestReachedRosterRows(actions, isCommittedRecording, nowUT);
            List<string> names = NamesWhoseLatestRowIs(latest, GameActionType.KerbalRescue);
            for (int i = 0; i < names.Count; i++)
            {
                GameAction row = latest[names[i]];
                double flightEndUT = ResolveRescueFlightEndUT(actions, row, isCommittedRecording, recordingInfo);
                if (flightEndUT > nowUT)
                {
                    ParsekLog.VerboseRateLimited(Tag, "rescue-flight-not-ended|" + names[i],
                        $"Committed rescue of '{names[i]}' (row ut=" +
                        row.UT.ToString("R", CultureInfo.InvariantCulture) +
                        ") waits for the flight that rescued him to end at ut=" +
                        flightEndUT.ToString("R", CultureInfo.InvariantCulture) +
                        " (now=" + nowUT.ToString("R", CultureInfo.InvariantCulture) +
                        "); he stays held as the load left him");
                    continue;
                }
                result.Add(new KerbalsModule.RescueToMake(names[i], row.KerbalRole));
            }
            return result;
        }

        /// <summary>
        /// Pure: when the flight that rescued a kerbal ends, as far as he is concerned: the
        /// latest end among his rescue row's recording and every committed
        /// <see cref="GameActionType.KerbalAssignment"/> row naming him whose recording is in
        /// that recording's tree (the leg that carries him last: recovered, or aboard the
        /// vessel its tip spawns), and never before the rescue row itself. An ownerless rescue
        /// (no recording, e.g. a recovery from the Tracking Station), or one whose recording
        /// <paramref name="recordingInfo"/> does not know, ends at its row.
        /// </summary>
        internal static double ResolveRescueFlightEndUT(
            IReadOnlyList<GameAction> actions, GameAction rescueRow, Func<string, bool> isCommittedRecording,
            Func<string, RescueFlightRecordingInfo?> recordingInfo)
        {
            if (rescueRow == null) return double.NaN;
            double endUT = rescueRow.UT;
            if (string.IsNullOrEmpty(rescueRow.RecordingId) || recordingInfo == null)
                return endUT;
            RescueFlightRecordingInfo? own = recordingInfo(rescueRow.RecordingId);
            if (!own.HasValue)
                return endUT;
            endUT = LaterFiniteUT(endUT, own.Value.EndUT);
            string treeId = own.Value.TreeId;
            if (string.IsNullOrEmpty(treeId) || actions == null)
                return endUT;
            for (int i = 0; i < actions.Count; i++)
            {
                GameAction a = actions[i];
                if (a == null || a.Type != GameActionType.KerbalAssignment
                    || !string.Equals(a.KerbalName, rescueRow.KerbalName, StringComparison.Ordinal)
                    || string.IsNullOrEmpty(a.RecordingId))
                    continue;
                if (isCommittedRecording == null || !isCommittedRecording(a.RecordingId))
                    continue;
                RescueFlightRecordingInfo? leg = recordingInfo(a.RecordingId);
                if (!leg.HasValue || !string.Equals(leg.Value.TreeId, treeId, StringComparison.Ordinal))
                    continue;
                endUT = LaterFiniteUT(endUT, leg.Value.EndUT);
            }
            return endUT;
        }

        private static double LaterFiniteUT(double a, double b)
        {
            if (double.IsNaN(b) || double.IsInfinity(b)) return a;
            return b > a ? b : a;
        }

        /// <summary>
        /// Pure: per kerbal name, the latest committed row at or before
        /// <paramref name="nowUT"/> (walk order) among the roster-creating rows and the
        /// dismissals. A row tagged to a recording outside the committed set
        /// (<paramref name="isCommittedRecording"/>; null treats every tagged row as not
        /// committed) is not counted.
        /// </summary>
        private static Dictionary<string, GameAction> CollectLatestReachedRosterRows(
            IReadOnlyList<GameAction> actions, Func<string, bool> isCommittedRecording, double nowUT)
        {
            var latest = new Dictionary<string, GameAction>(StringComparer.Ordinal);
            if (actions == null)
                return latest;
            for (int i = 0; i < actions.Count; i++)
            {
                GameAction a = actions[i];
                if (a == null || string.IsNullOrEmpty(a.KerbalName)) continue;
                string joined;
                if (a.Type != GameActionType.KerbalDismissal
                    && !KerbalsModule.TryGetRosterCreatedKerbalName(a, out joined))
                    continue;
                if (a.UT > nowUT) continue;
                if (!string.IsNullOrEmpty(a.RecordingId)
                    && (isCommittedRecording == null || !isCommittedRecording(a.RecordingId)))
                    continue;
                GameAction held;
                if (!latest.TryGetValue(a.KerbalName, out held)
                    || RecalculationEngine.CompareWalkOrder(a, held) > 0)
                    latest[a.KerbalName] = a;
            }
            return latest;
        }

        private static List<string> NamesWhoseLatestRowIs(
            Dictionary<string, GameAction> latest, GameActionType type)
        {
            var names = new List<string>();
            foreach (var kv in latest)
                if (kv.Value.Type == type)
                    names.Add(kv.Key);
            names.Sort(StringComparer.Ordinal);
            return names;
        }

        /// <summary>
        /// The committed KerbalHire rows of <paramref name="actions"/> whose funds row
        /// <paramref name="funds"/> counts as not applied (a NaN effect: the last funds patch
        /// saw it ahead of its cutoff). Empty when the reference holds none. A hire the walk
        /// already owns (design 3.15 step 6) is left out: it is never charged, so it makes
        /// nobody.
        /// </summary>
        internal static List<GameAction> CollectHireRowsNotAppliedByFunds(
            StockPoolReferenceState funds, IList<GameAction> actions)
        {
            var rows = new List<GameAction>();
            if (funds == null || !funds.Initialized || funds.Counted.Count == 0 || actions == null)
                return rows;
            HashSet<GameAction> ownedPurchases = null;
            for (int i = 0; i < actions.Count; i++)
            {
                GameAction a = actions[i];
                if (a == null || a.Type != GameActionType.KerbalHire
                    || string.IsNullOrEmpty(a.ActionId) || string.IsNullOrEmpty(a.KerbalName))
                    continue;
                if (ownedPurchases == null)
                    ownedPurchases = PurchaseStateRule.CollectAlreadyOwned(actions as IReadOnlyList<GameAction> ?? new List<GameAction>(actions));
                if (ownedPurchases.Contains(a))
                    continue;
                CountedRow counted;
                if (funds.Counted.TryGetValue(a.ActionId, out counted) && double.IsNaN(counted.Effect))
                    rows.Add(a);
            }
            return rows;
        }

        /// <summary>
        /// Pure: the hire rows to make after one pass. A clock crossing's reached hires when its
        /// funds patch applied them, plus every row
        /// of <paramref name="unappliedBefore"/> that <paramref name="fundsAfter"/> now counts
        /// as applied: a hire whose crossing skipped the funds patch is made by the later pass
        /// that takes its cost. Ordered, one row per kerbal (the first reached): the row
        /// itself, so the hire pass knows whether the row it reached is a debug-menu creation
        /// row (<see cref="KerbalsModule.ReachedCreationRow"/>) and not only a name.
        /// </summary>
        internal static List<GameAction> ResolveCommittedHiresToMake(
            KspStatePatcher.ClockCrossing crossing, IList<GameAction> unappliedBefore,
            StockPoolReferenceState fundsAfter)
        {
            var rows = new List<GameAction>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            if (crossing != null && crossing.FundsApplied)
            {
                for (int i = 0; i < crossing.CrossedHireRows.Count; i++)
                {
                    GameAction row = crossing.CrossedHireRows[i];
                    if (row != null && !string.IsNullOrEmpty(row.KerbalName) && seen.Add(row.KerbalName))
                        rows.Add(row);
                }
            }
            if (unappliedBefore != null && fundsAfter != null)
            {
                int applied = 0;
                for (int i = 0; i < unappliedBefore.Count; i++)
                {
                    GameAction a = unappliedBefore[i];
                    CountedRow counted;
                    if (a == null || !fundsAfter.Counted.TryGetValue(a.ActionId, out counted)
                        || double.IsNaN(counted.Effect))
                        continue;
                    applied++;
                    if (!string.IsNullOrEmpty(a.KerbalName) && seen.Add(a.KerbalName))
                        rows.Add(a);
                }
                if (applied > 0)
                    ParsekLog.Info(Tag,
                        $"Committed hire row(s) applied by this funds patch: count={applied.ToString(CultureInfo.InvariantCulture)} " +
                        $"crossing={(crossing != null)}");
            }
            return rows;
        }

        /// <summary>
        /// Builds the LedgerTrace Tier-A structural snapshot from the orchestrator's
        /// recalc modules + the per-recalc locals already in hand. Reads only module
        /// getters and the supplied locals (no direct Ledger.Actions /
        /// RecordingStore.CommittedRecordings read — ERS/ELS routing rule). The facility
        /// list is a compact, sorted name:level string so the structural line stays
        /// grep-stable across recalcs.
        /// </summary>
        private static LedgerTrace.LedgerStructuralSnapshot BuildLedgerStructuralSnapshot(
            HashSet<string> targetTechIds,
            double? cutoff,
            bool authoritativeReduction)
        {
            var ic = System.Globalization.CultureInfo.InvariantCulture;

            double funds = fundsModule != null ? fundsModule.GetAvailableFunds() : double.NaN;
            double science = scienceModule != null ? scienceModule.GetAvailableScience() : double.NaN;
            double rep = reputationModule != null ? reputationModule.GetRunningRep() : double.NaN;

            string facilities = string.Empty;
            if (facilitiesModule != null)
            {
                var all = facilitiesModule.GetAllFacilities();
                if (all != null && all.Count > 0)
                {
                    var entries = new List<string>(all.Count);
                    foreach (var kvp in all)
                        entries.Add(kvp.Key + ":" + kvp.Value.Level.ToString(ic));
                    entries.Sort(StringComparer.Ordinal);
                    facilities = string.Join(",", entries.ToArray());
                }
            }

            int contractCount = 0;
            if (contractsModule != null)
            {
                var activeIds = contractsModule.GetActiveContractIds();
                contractCount = activeIds != null ? activeIds.Count : 0;
            }

            return new LedgerTrace.LedgerStructuralSnapshot
            {
                Funds = funds,
                Science = science,
                Reputation = rep,
                Facilities = facilities,
                // Count of nodes THIS patch targeted (the local targetTechIds set), NOT
                // the whole career tree. Null on a non-cutoff / live recalc (no tech
                // cutoff scoped) -> 0; do not read 0 here as "no tech unlocked".
                TargetTechNodes = targetTechIds != null ? targetTechIds.Count : 0,
                Contracts = contractCount,
                Cutoff = cutoff,
                AuthoritativeReduction = authoritativeReduction
            };
        }

        internal static HashSet<string> BuildTombstonedFacilityIdsForPatch()
        {
            var tombstonedActionIds = BuildTombstonedActionIds();
            if (tombstonedActionIds == null)
                return null;

            var facilityIds = new HashSet<string>(StringComparer.Ordinal);
            var source = Ledger.Actions;
            for (int i = 0; i < source.Count; i++)
            {
                var action = source[i];
                if (action == null ||
                    string.IsNullOrEmpty(action.ActionId) ||
                    string.IsNullOrEmpty(action.FacilityId))
                {
                    continue;
                }

                switch (action.Type)
                {
                    case GameActionType.FacilityUpgrade:
                    case GameActionType.FacilityDestruction:
                    case GameActionType.FacilityRepair:
                        if (tombstonedActionIds.Contains(action.ActionId))
                            facilityIds.Add(action.FacilityId);
                        break;
                }
            }

            return facilityIds.Count == 0 ? null : facilityIds;
        }

        internal static HashSet<Guid> BuildTombstonedContractGuidsForPatch()
        {
            var tombstonedActionIds = BuildTombstonedActionIds();
            if (tombstonedActionIds == null)
                return null;

            var contractIds = new HashSet<Guid>();
            var source = Ledger.Actions;
            for (int i = 0; i < source.Count; i++)
            {
                var action = source[i];
                if (action == null ||
                    string.IsNullOrEmpty(action.ActionId) ||
                    string.IsNullOrEmpty(action.ContractId) ||
                    !tombstonedActionIds.Contains(action.ActionId))
                {
                    continue;
                }

                switch (action.Type)
                {
                    case GameActionType.ContractAccept:
                    case GameActionType.ContractComplete:
                    case GameActionType.ContractFail:
                    case GameActionType.ContractCancel:
                        Guid contractGuid;
                        if (Guid.TryParse(action.ContractId, out contractGuid))
                            contractIds.Add(contractGuid);
                        break;
                }
            }

            return contractIds.Count == 0 ? null : contractIds;
        }

        /// <summary>
        /// Pure core of <see cref="BuildContractReinstateCutoffsForPatch"/>: folds one
        /// (contract guid, retiring-recording StartUT) pair into the running per-guid
        /// MINIMUM. The minimum is correct because a contract retired by two different
        /// merges must be rebuilt at the EARLIEST point the timeline rewound to — a later
        /// cutoff would reinstate progress a subsequent rewind already discarded.
        /// </summary>
        internal static void FoldContractReinstateCutoff(
            Dictionary<Guid, double> cutoffs, Guid contractGuid, double retiringStartUt)
        {
            if (cutoffs == null || double.IsNaN(retiringStartUt))
                return;

            double existing;
            if (cutoffs.TryGetValue(contractGuid, out existing))
            {
                if (retiringStartUt < existing)
                    cutoffs[contractGuid] = retiringStartUt;
            }
            else
            {
                cutoffs[contractGuid] = retiringStartUt;
            }
        }

        /// <summary>
        /// Per-contract "rebuild it as of THIS UT" cutoffs for
        /// <c>KspStatePatcher.PatchContracts</c>.
        ///
        /// <para>
        /// A contract reaches the rebuild loop because a merge tombstoned its terminal
        /// action while its accept survives. The state it should come back as is the state
        /// it had when the timeline rewound — the StartUT of the recording whose merge
        /// wrote the tombstone, which IS the rewind point. Without this the rebuild fell
        /// back to the zero-progress accept-time snapshot, so a half-finished contract came
        /// back from a merge with all of its parameter progress erased.
        /// </para>
        ///
        /// Returns null when no tombstone maps to a contract, which selects the historical
        /// accept-time behavior everywhere.
        ///
        /// <para>
        /// [ERS-exempt] Reads the RAW ledger and the RAW committed list for the same reason
        /// <see cref="BuildTombstonedContractGuidsForPatch"/> does: tombstones ARE the ELS
        /// filter, so routing this scan through ELS would hide exactly the actions it exists
        /// to find, and the retiring recording is resolved by id (a data lookup, not a
        /// visibility walk).
        /// </para>
        /// </summary>
        internal static Dictionary<Guid, double> BuildContractReinstateCutoffsForPatch()
        {
            var scenario = ParsekScenario.Instance;
            if (object.ReferenceEquals(null, scenario) ||
                scenario.LedgerTombstones == null ||
                scenario.LedgerTombstones.Count == 0)
            {
                return null;
            }

            // actionId -> contract guid, for contract-shaped actions only.
            var source = Ledger.Actions;
            var contractGuidByActionId = MapContractGuidsByActionId(source);

            if (contractGuidByActionId.Count == 0)
                return null;

            var startUtByRecordingId = new Dictionary<string, double>(StringComparer.Ordinal);
            var cutoffs = new Dictionary<Guid, double>();
            for (int i = 0; i < scenario.LedgerTombstones.Count; i++)
            {
                var tombstone = scenario.LedgerTombstones[i];
                if (tombstone == null ||
                    string.IsNullOrEmpty(tombstone.ActionId) ||
                    string.IsNullOrEmpty(tombstone.RetiringRecordingId))
                {
                    continue;
                }

                Guid contractGuid;
                if (!contractGuidByActionId.TryGetValue(tombstone.ActionId, out contractGuid))
                    continue;

                double startUt = ResolveContractReinstateStartUt(tombstone, startUtByRecordingId);

                FoldContractReinstateCutoff(cutoffs, contractGuid, startUt);
            }

            return cutoffs.Count == 0 ? null : cutoffs;
        }

        /// <summary>
        /// The first step of <see cref="BuildContractReinstateCutoffsForPatch"/>: each
        /// contract-shaped row's ActionId mapped to its parsed contract guid (rows without an
        /// id, a contract id or a parseable guid are left out; a repeated id keeps the last).
        /// </summary>
        internal static Dictionary<string, Guid> MapContractGuidsByActionId(
            IReadOnlyList<GameAction> source)
        {
            var contractGuidByActionId = new Dictionary<string, Guid>(StringComparer.Ordinal);
            for (int i = 0; i < source.Count; i++)
            {
                var action = source[i];
                if (action == null ||
                    string.IsNullOrEmpty(action.ActionId) ||
                    string.IsNullOrEmpty(action.ContractId))
                {
                    continue;
                }

                switch (action.Type)
                {
                    case GameActionType.ContractAccept:
                    case GameActionType.ContractComplete:
                    case GameActionType.ContractFail:
                    case GameActionType.ContractCancel:
                        Guid parsed;
                        if (Guid.TryParse(action.ContractId, out parsed))
                            contractGuidByActionId[action.ActionId] = parsed;
                        break;
                }
            }

            return contractGuidByActionId;
        }

        /// <summary>
        /// The cutoff UT one tombstone gives in <see cref="BuildContractReinstateCutoffsForPatch"/>:
        /// the StartUT of its retiring recording (looked up once per recording id and cached
        /// in <paramref name="startUtByRecordingId"/>), else the tombstone's own UT.
        /// </summary>
        internal static double ResolveContractReinstateStartUt(
            LedgerTombstone tombstone, Dictionary<string, double> startUtByRecordingId)
        {
            double startUt;
            if (!startUtByRecordingId.TryGetValue(tombstone.RetiringRecordingId, out startUt))
            {
                startUt = double.NaN;
                var committed = RecordingStore.CommittedRecordings;
                for (int r = 0; r < committed.Count; r++)
                {
                    var rec = committed[r];
                    if (rec != null &&
                        string.Equals(rec.RecordingId, tombstone.RetiringRecordingId, StringComparison.Ordinal))
                    {
                        startUt = rec.StartUT;
                        break;
                    }
                }
                startUtByRecordingId[tombstone.RetiringRecordingId] = startUt;
            }

            if (double.IsNaN(startUt))
            {
                // The retiring recording is gone (discarded tree, pruned attempt). Fall
                // back to the tombstone's own UT — the merge clock, which is at or after
                // the rewind in every production path, so the selection stays bounded.
                startUt = tombstone.UT;
            }

            return startUt;
        }

        private static HashSet<string> BuildTombstonedScienceSpendingNodeIds()
        {
            var tombstonedActionIds = BuildTombstonedActionIds();
            if (tombstonedActionIds == null)
                return null;

            var excludedTechIds = new HashSet<string>(StringComparer.Ordinal);
            var source = Ledger.Actions;
            for (int i = 0; i < source.Count; i++)
            {
                var action = source[i];
                if (action == null ||
                    action.Type != GameActionType.ScienceSpending ||
                    string.IsNullOrEmpty(action.ActionId) ||
                    string.IsNullOrEmpty(action.NodeId))
                {
                    continue;
                }

                if (tombstonedActionIds.Contains(action.ActionId))
                    excludedTechIds.Add(action.NodeId);
            }

            return excludedTechIds.Count == 0 ? null : excludedTechIds;
        }

        private static HashSet<string> BuildTombstonedActionIds()
        {
            var scenario = ParsekScenario.Instance;
            if (object.ReferenceEquals(null, scenario) ||
                scenario.LedgerTombstones == null ||
                scenario.LedgerTombstones.Count == 0)
            {
                return null;
            }

            var tombstonedActionIds = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < scenario.LedgerTombstones.Count; i++)
            {
                var tombstone = scenario.LedgerTombstones[i];
                if (tombstone == null || string.IsNullOrEmpty(tombstone.ActionId))
                    continue;
                tombstonedActionIds.Add(tombstone.ActionId);
            }

            if (tombstonedActionIds.Count == 0)
                return null;
            return tombstonedActionIds;
        }

        internal static bool HasActionsAfterUT(double ut)
        {
            return TryGetNextActionUTAfter(ut, out _);
        }

        /// <summary>
        /// True when <paramref name="ut"/> is a real, initialized game-clock value that can
        /// safely be used as a current-timeline cutoff. During a cold
        /// <c>ScenarioModule.OnLoad</c> (and the deferred-seed coroutine that may run before
        /// the universe clock is set up), <see cref="Planetarium.GetUniversalTime"/> returns
        /// <c>0</c> before time is initialized. Cutting the committed ledger off at UT=0 then
        /// filters out an entire established career as if it were "future" (BUG-F: cold-loading
        /// a career wiped funds to the starting seed and science to 0). A non-positive UT means
        /// the clock is not ready, so callers must fall back to the safe full replay
        /// (<see cref="RecalculateAndPatch"/>, cutoffUT=null) which replays every committed
        /// action. A genuine career clock is always well above 0, so this never blocks a real
        /// post-rewind / future-timeline cutoff (those carry a valid positive UT).
        /// </summary>
        internal static bool IsCurrentUtReadyForCutoff(double ut)
        {
            return ut > 0.0;
        }

        internal static bool TryGetNextActionUTAfter(double ut, out double nextActionUT)
        {
            nextActionUT = double.PositiveInfinity;
            bool found = false;
            for (int i = 0; i < Ledger.Actions.Count; i++)
            {
                var action = Ledger.Actions[i];
                if (action == null)
                    continue;
                if (RecalculationEngine.IsSeedType(action.Type))
                    continue;
                // No walk result depends on one: ModProgressKeeper applies it by its own clock,
                // and a mapping satellite writes one every few minutes.
                if (ModProgressRows.IsModProgressRow(action))
                    continue;
                if (action.UT <= ut)
                    continue;

                if (!found || action.UT < nextActionUT)
                {
                    nextActionUT = action.UT;
                    found = true;
                }
            }

            return found;
        }

        /// <summary>
        /// Whether the flight clock may pass from <paramref name="afterUT"/> (the ledger's now at
        /// the last row the clock reached, exclusive) to <paramref name="currentUT"/> with no
        /// recalculation: every row it reached is a crew assignment and nothing else the clock
        /// decides became due (<see cref="WhyCrossingRecalculates"/>). A crew hold that ends is
        /// not asked here: the flight clock has its own check
        /// (<see cref="RecalculateIfKerbalReservationReleaseDue"/>). Asked once per reached row.
        /// A row a live event booked and recalculated at once is passed too
        /// (<see cref="LiveBookedRows.IsRecalculated"/>).
        /// </summary>
        internal static bool ClockPassesCrewRowsOnly(double afterUT, double currentUT)
        {
            return ClockPassesWithoutRecalculation(afterUT, currentUT, passCrewRows: true);
        }

        /// <summary>
        /// The flight clock's rule inside a Mission Rewatch visit: <see cref="ClockPassesCrewRowsOnly"/>,
        /// plus the rows that only move a pool or record a world-first
        /// (<see cref="IsPoolOrWorldFirstRow"/>). The visit's career is thrown away by the
        /// return's restore, so nobody is owed such a row at its own instant; the next
        /// recalculation of the visit reads the whole ledger up to its clock and applies them
        /// all. Its patch does not read them as a leak: the stock pool reference holds each as a
        /// row that was ahead of the clock at the last patch, which stock never applied. Rows
        /// that change the world (buildings, contracts, crew, tech, strategies) still
        /// recalculate at their own instant.
        /// </summary>
        internal static bool ClockPassesCrewAndPoolRows(double afterUT, double currentUT)
        {
            return ClockPassesWithoutRecalculation(afterUT, currentUT, passCrewRows: true, passPoolRows: true);
        }

        /// <summary>
        /// Pure: true for a row that moves the funds, science or reputation pool or records a
        /// world-first, and does nothing else. The world-firsts themselves are marked in stock by
        /// <see cref="CommittedMilestoneClockCursor"/>, whose clock does not wait for a walk.
        /// </summary>
        internal static bool IsPoolOrWorldFirstRow(GameActionType type)
        {
            switch (type)
            {
                case GameActionType.ScienceEarning:
                case GameActionType.ScienceLabEarning:
                case GameActionType.FundsEarning:
                case GameActionType.ReputationEarning:
                case GameActionType.ReputationPenalty:
                case GameActionType.StockPoolAdjustment:
                case GameActionType.MilestoneAchievement:
                case GameActionType.MilestoneKindAchieved:
                case GameActionType.MilestoneRecordReached:
                    return true;
                default:
                    return false;
            }
        }

        /// <summary>
        /// The Space Center and Tracking Station form of <see cref="ClockPassesCrewRowsOnly"/>:
        /// their clocks recalculate at every committed row, crew assignments included, and pass
        /// only the rows whose own live event already recalculated.
        /// </summary>
        internal static bool ClockPassesRecalculatedRowsOnly(double afterUT, double currentUT)
        {
            return ClockPassesWithoutRecalculation(afterUT, currentUT, passCrewRows: false);
        }

        private static bool ClockPassesWithoutRecalculation(
            double afterUT, double currentUT, bool passCrewRows, bool passPoolRows = false)
        {
            Func<string, RescueFlightRecordingInfo?> recordingInfo = null;
            HashSet<string> tombstoned = null;
            bool tombstonesRead = false;
            int resolvedDeadlinesPassed;
            int recalculatedRows = 0;
            int poolRows = 0;
            string why = WhyCrossingRecalculates(Ledger.Actions, afterUT, currentUT, rescue =>
            {
                recordingInfo = recordingInfo ?? EffectiveRescueFlightInfo();
                return ResolveRescueFlightEndUT(Ledger.Actions, rescue, IsCommittedRowRecording, recordingInfo);
            }, row => passCrewRows && kerbalsModule != null
                && kerbalsModule.ReachedAssignmentLeavesSlots(row.KerbalName, currentUT),
            row =>
            {
                // The walk reads the effective ledger: a tombstoned row resolves nothing there.
                if (!tombstonesRead)
                {
                    tombstoned = BuildTombstonedActionIds();
                    tombstonesRead = true;
                }
                return tombstoned != null && row.ActionId != null && tombstoned.Contains(row.ActionId);
            }, out resolvedDeadlinesPassed, row =>
            {
                if (!LiveBookedRows.IsRecalculated(row))
                    return false;
                recalculatedRows++;
                return true;
            }, LiveBookedRows.LastWalkReachedEveryRow(Ledger.StateVersion), row =>
            {
                if (!passPoolRows || !IsPoolOrWorldFirstRow(row.Type))
                    return false;
                poolRows++;
                return true;
            });
            // The held-through floor ends at a clock-advance recalculation past it.
            if (why == null && recalculatedRows > 0 && LedgerHeldWindow.IsSet)
                why = "the ledger held-through UT is still set";
            // A walk that threw partway, a crew hold release's included, is tried again here.
            if (why == null && lastRecalculationUnfinished)
                why = "the last recalculation did not finish";
            // While a flight tree defers the patch there is none to make here. Otherwise this
            // clock's patch would bring the game up to a walk that could not patch, and file a
            // pool that moved as a stock pool adjustment dated here.
            // A rewatch visit leaves its live pool rows to the next recalculation too, so a moved
            // pool is expected there.
            if (why == null && GetKspPatchDeferralReason() == null)
                why = lastPatchDeferred ? "the last patch was deferred"
                    : !passPoolRows && KspStatePatcher.LivePoolsMovedSinceLastPatch() ? "a stock pool moved since the last patch"
                    : null;
            ParsekLog.Verbose(Tag,
                (passCrewRows ? "Flight clock crossing: window=(" : "Scene clock crossing: window=(") +
                afterUT.ToString("R", CultureInfo.InvariantCulture) + ", " +
                currentUT.ToString("R", CultureInfo.InvariantCulture) + "] " +
                (why != null ? "recalculates for: " + why
                    : poolRows > 0 ? "passed, " + poolRows.ToString(CultureInfo.InvariantCulture)
                        + " pool or world-first row(s) left to the next recalculation of this rewatch"
                    : recalculatedRows == 0 ? "passed, crew assignments only"
                    : "passed, " + recalculatedRows.ToString(CultureInfo.InvariantCulture)
                        + " row(s) already recalculated by their own live event") +
                (resolvedDeadlinesPassed > 0
                    ? " (deadlines of contracts resolved before the stretch read as nothing due: "
                        + resolvedDeadlinesPassed.ToString(CultureInfo.InvariantCulture) + ")"
                    : ""));
            return why == null;
        }

        /// <summary>
        /// Pure: why the clock moving over (<paramref name="afterUT"/>, <paramref name="currentUT"/>]
        /// needs a recalculation, or null when it changes nothing. The reservations come from
        /// every committed assignment whatever the clock, and no pool, contract, building, tech
        /// or world-first reads one. Needed for: any other row; an assignment whose walk would
        /// change a crew slot (<see cref="KerbalsModule.ReachedAssignmentLeavesSlots"/>); the
        /// ledger's last row (from there the walk has no cutoff, and only such
        /// a walk applies kerbal experience); a contract deadline (the walk charges an unresolved
        /// contract's penalty at the first clock past it); the end of a flight that rescued a
        /// kerbal (the pass that makes him crew waits for it).
        /// </summary>
        internal static string WhyCrossingRecalculates(
            IReadOnlyList<GameAction> actions, double afterUT, double currentUT,
            Func<GameAction, double> rescueFlightEndUT, Func<GameAction, bool> assignmentLeavesSlots)
        {
            int resolvedDeadlinesPassed;
            return WhyCrossingRecalculates(actions, afterUT, currentUT, rescueFlightEndUT,
                assignmentLeavesSlots, null, out resolvedDeadlinesPassed);
        }

        /// <summary>
        /// <see cref="WhyCrossingRecalculates(IReadOnlyList{GameAction}, double, double, Func{GameAction, double}, Func{GameAction, bool})"/>
        /// with the effective ledger's tombstones (<paramref name="isTombstoned"/>, null: none) and
        /// the count of contract deadlines in the stretch that need nothing because the contract
        /// was resolved before it (<see cref="IsContractResolvedForDeadlineByClock"/>). The walk
        /// charges a deadline only to a contract it still tracks
        /// (<see cref="ContractsModule.PrePass(List{GameAction}, double?, double?)"/>), so the
        /// deadline of a contract completed on time, failed or cancelled long before changes no
        /// career value (todo REWATCH-ATMO-ENTRY-RECALC: a rewatch's atmosphere entry walked the
        /// whole ledger for the deadline of a contract completed years earlier).
        /// <paramref name="alreadyRecalculated"/> names the rows a live event booked and
        /// recalculated at once (null: none). With such a row in the stretch, the end of the
        /// ledger needs nothing either when that recalculation had no cutoff and no row changed
        /// since (<paramref name="lastWalkReachedEveryRow"/>).
        /// <paramref name="leftToNextWalk"/> names the rows the caller leaves to its next
        /// recalculation (null: none); the ledger's last row still recalculates.
        /// </summary>
        internal static string WhyCrossingRecalculates(
            IReadOnlyList<GameAction> actions, double afterUT, double currentUT,
            Func<GameAction, double> rescueFlightEndUT, Func<GameAction, bool> assignmentLeavesSlots,
            Func<GameAction, bool> isTombstoned, out int resolvedDeadlinesPassed,
            Func<GameAction, bool> alreadyRecalculated = null, bool lastWalkReachedEveryRow = false,
            Func<GameAction, bool> leftToNextWalk = null)
        {
            resolvedDeadlinesPassed = 0;
            bool rowAhead = false;
            bool recalculatedRowReached = false;
            for (int i = 0; i < actions.Count; i++)
            {
                GameAction a = actions[i];
                if (a == null || RecalculationEngine.IsSeedType(a.Type) || ModProgressRows.IsModProgressRow(a))
                    continue;
                if (a.UT > currentUT)
                {
                    rowAhead = true;
                    continue;
                }
                if (a.UT > afterUT && a.Type != GameActionType.KerbalAssignment)
                {
                    if (alreadyRecalculated != null && alreadyRecalculated(a))
                        recalculatedRowReached = true;
                    else if (leftToNextWalk == null || !leftToNextWalk(a))
                        return a.Type + " row";
                }
                else if (a.UT > afterUT && !assignmentLeavesSlots(a))
                    return "crew slot of " + a.KerbalName;
                // At afterUT itself counts: the last walk may have judged it a moment too early.
                if (a.Type == GameActionType.ContractAccept
                    && a.DeadlineUT >= afterUT && a.DeadlineUT <= currentUT)
                {
                    if (!IsContractResolvedForDeadlineByClock(actions, a, currentUT, isTombstoned))
                        return "contract deadline";
                    resolvedDeadlinesPassed++;
                }
                if (a.Type == GameActionType.KerbalRescue)
                {
                    double endUT = rescueFlightEndUT(a);
                    if (endUT > afterUT && endUT <= currentUT)
                        return "end of a rescue flight";
                }
            }
            return rowAhead || (recalculatedRowReached && lastWalkReachedEveryRow)
                ? null
                : "last row of the ledger";
        }

        /// <summary>
        /// Pure: true when the walk at a clock of <paramref name="clockUT"/> no longer tracks
        /// <paramref name="accept"/>'s deadline, so reaching it charges nothing: a later row of
        /// the same contract at or before the clock, not tombstoned, resolves it the way
        /// <see cref="ContractsModule.PrePass(List{GameAction}, double?, double?)"/> reads one (a
        /// fail or a cancel; a completion before the deadline, or a gap takeover row). Only
        /// rows strictly after the accept count: the walk's order between two rows at one UT
        /// is not read here, so such a pair keeps the recalculation. A row after the clock
        /// is the committed future and resolves nothing yet.
        /// </summary>
        internal static bool IsContractResolvedForDeadlineByClock(
            IReadOnlyList<GameAction> actions, GameAction accept, double clockUT,
            Func<GameAction, bool> isTombstoned)
        {
            if (actions == null || accept == null || string.IsNullOrEmpty(accept.ContractId))
                return false;
            for (int i = 0; i < actions.Count; i++)
            {
                GameAction r = actions[i];
                if (r == null || ReferenceEquals(r, accept))
                    continue;
                if (!string.Equals(r.ContractId, accept.ContractId, StringComparison.Ordinal))
                    continue;
                if (!(r.UT > accept.UT) || r.UT > clockUT)
                    continue;
                bool resolves;
                switch (r.Type)
                {
                    case GameActionType.ContractFail:
                    case GameActionType.ContractCancel:
                        resolves = true;
                        break;
                    case GameActionType.ContractComplete:
                        resolves = r.IsGapTakeoverRow
                            || ContractsModule.IsBeforeContractDeadline(r.UT, accept.DeadlineUT, accept.UT);
                        break;
                    default:
                        resolves = false;
                        break;
                }
                if (resolves && (isTombstoned == null || !isTombstoned(r)))
                    return true;
            }
            return false;
        }

        private static string GetKspPatchDeferralReason()
        {
            bool hasActiveUncommittedTree = GameStateRecorder.HasActiveUncommittedTree();
            bool hasLiveRecorder = GameStateRecorder.HasLiveRecorder();
            bool hasPendingTree = PendingTreeSlot.HasPendingTree;
            if (!hasActiveUncommittedTree && !hasPendingTree)
                return null;

            string reason = null;
            if (hasLiveRecorder)
                reason = "live recorder active";
            else if (hasActiveUncommittedTree)
                reason = "active uncommitted flight tree";

            if (hasPendingTree)
            {
                string treeName = PendingTreeSlot.PendingTree?.TreeName;
                string pendingReason = string.IsNullOrEmpty(treeName)
                    ? $"pending tree state={PendingTreeSlot.PendingTreeStateValue}"
                    : $"pending tree '{treeName}' state={PendingTreeSlot.PendingTreeStateValue}";
                reason = string.IsNullOrEmpty(reason)
                    ? pendingReason
                    : reason + "; " + pendingReason;
            }

            return reason;
        }

        /// <summary>
        /// Rebuilds the committed science subjects dictionary via
        /// <see cref="GameStateStore.RebuildCommittedScienceSubjects"/>
        /// from the full surviving ledger action set. This is intentionally separate
        /// from the live <see cref="ScienceModule"/> state: cutoff walks keep that
        /// module at the current UT for KSP patching, while this persisted cache is
        /// used as a future load-recovery source of truth.
        /// </summary>
        private static void RebuildCommittedScienceFromSurvivingLedger(
            IReadOnlyList<GameAction> actions)
        {
            int scienceActionCount;
            var pairs = BuildCommittedScienceSubjectCredits(actions, out scienceActionCount);
            GameStateStore.RebuildCommittedScienceSubjects(pairs);

            int actionCount = actions == null ? 0 : actions.Count;
            ParsekLog.Verbose(Tag,
                "RebuildCommittedScienceFromSurvivingLedger: rebuilt committedScienceSubjects " +
                $"from surviving ledger (subjects={pairs.Count}, scienceActions={scienceActionCount}, " +
                $"actions={actionCount})");
        }

        private struct CommittedScienceCreditState
        {
            public double CreditedTotal;
            public double MaxValue;
        }

        /// <summary>
        /// Pure: each subject's credited science over <paramref name="actions"/> in walk order,
        /// under the walk's own cap rule. With a <paramref name="seed"/> a subject starts at the
        /// science it held before Parsek, as <see cref="ScienceModule"/> starts it: the live
        /// mirror passes one because it is compared with stock's whole subject. The persisted
        /// committed-science store passes none: its rows are what the ledger holds, and a seed
        /// in it would be counted twice when the store is read back.
        /// </summary>
        internal static List<KeyValuePair<string, float>> BuildCommittedScienceSubjectCredits(
            IReadOnlyList<GameAction> actions,
            out int scienceActionCount,
            PreLedgerSubjectSeed seed = null)
        {
            scienceActionCount = 0;
            var pairs = new List<KeyValuePair<string, float>>();
            if (actions == null || actions.Count == 0)
                return pairs;

            var scienceActions = new List<GameAction>();
            for (int i = 0; i < actions.Count; i++)
            {
                var action = actions[i];
                if (action == null ||
                    action.Type != GameActionType.ScienceEarning ||
                    string.IsNullOrEmpty(action.SubjectId) ||
                    action.ScienceAwarded <= 0f)
                {
                    continue;
                }

                scienceActions.Add(action);
            }

            scienceActionCount = scienceActions.Count;
            if (scienceActionCount == 0)
                return pairs;

            var sorted = RecalculationEngine.SortActions(scienceActions);
            var credits = new Dictionary<string, CommittedScienceCreditState>(
                StringComparer.Ordinal);

            for (int i = 0; i < sorted.Count; i++)
            {
                var action = sorted[i];
                string subjectId = action.SubjectId;

                CommittedScienceCreditState state;
                if (!credits.TryGetValue(subjectId, out state))
                {
                    state = new CommittedScienceCreditState
                    {
                        CreditedTotal = 0.0,
                        MaxValue = action.SubjectMaxValue
                    };
                    PreLedgerSubjectSeed.Entry start;
                    if (seed != null && seed.TryGet(subjectId, out start))
                        PreLedgerSubjectSeed.ResolveStart(start.Science, start.Cap, action.SubjectMaxValue,
                            out state.CreditedTotal, out state.MaxValue);
                }

                // Monotonic max-value assumption: a KSP science subject's cap should
                // stay stable or only increase across surviving ledger rows. Keep the
                // largest observed cap so older/migration rows with smaller caps cannot
                // reduce headroom that was available to later committed science.
                if (action.SubjectMaxValue > state.MaxValue)
                    state.MaxValue = action.SubjectMaxValue;

                double headroom = state.MaxValue - state.CreditedTotal;
                if (headroom < 0.0)
                    headroom = 0.0;

                double effectiveScience = Math.Min((double)action.ScienceAwarded, headroom);
                if (effectiveScience < 0.0)
                    effectiveScience = 0.0;

                state.CreditedTotal += effectiveScience;
                credits[subjectId] = state;
            }

            foreach (var kvp in credits)
            {
                if (kvp.Value.CreditedTotal > 0.0)
                    pairs.Add(new KeyValuePair<string, float>(
                        kvp.Key,
                        (float)kvp.Value.CreditedTotal));
            }

            return pairs;
        }
    }
}
