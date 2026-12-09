using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using UnityEngine;

namespace Parsek
{
    /// <summary>
    /// Rewind-to-Staging (Phase 4, design §5.1 + §6.1 + §7.1 + §7.4 + §7.19 +
    /// §7.27): creates a <see cref="RewindPoint"/> at a multi-controllable split.
    ///
    /// <para>
    /// <b>Two-step flow.</b> <see cref="Begin"/> runs synchronously in the same
    /// frame as <c>CreateSplitBranch</c>, builds the RP stub with an empty
    /// <see cref="RewindPoint.PidSlotMap"/> / <see cref="RewindPoint.RootPartPidMap"/>,
    /// appends it to <see cref="ParsekScenario.RewindPoints"/>, and stamps
    /// <see cref="BranchPoint.RewindPointId"/>. A coroutine started on the live
    /// <see cref="ParsekScenario"/> then defers one frame and performs the
    /// expensive work: high-warp drop, PID-map population from live vessels, a
    /// stock KSP <c>GamePersistence.SaveGame</c> to a temporary filename in the
    /// save root, and a compressed write to
    /// <c>saves/&lt;save&gt;/Parsek/RewindPoints/&lt;rpId&gt;.sfs.gz</c> (or, under ruling R10
    /// or when the compressed write fails, a move to <c>&lt;rpId&gt;.sfs</c>). The warp rate
    /// is restored in a <c>finally</c> so a mid-save throw does not leave the
    /// player stuck at rate 0.
    /// </para>
    ///
    /// <para>
    /// <b>Partial-failure tolerance (§7.4):</b> a slot whose live vessel cannot
    /// be resolved is marked <see cref="ChildSlot.Disabled"/> with a reason
    /// string; the RP is kept. If every slot fails, the RP is marked
    /// <see cref="RewindPoint.Corrupted"/> and kept for diagnostic visibility.
    /// The save file is never deleted on the failure path; a later session merge
    /// + reap decides whether to retain or discard it.
    /// </para>
    /// </summary>
    internal static class RewindPointAuthor
    {
        // Test seam: allows unit tests to run the normally-coroutine-backed
        // deferred body synchronously (no Unity MonoBehaviour runtime). When
        // non-null, Begin() invokes this instead of StartCoroutine().
        internal static Action<RewindPoint, RewindPointAuthorContext> SyncRunForTesting;

        /// <summary>
        /// True when a split of this type may carry a Rewind Point. Re-Fly is for
        /// vessel separations only (staging, decoupling, undocking, structural
        /// breakup): an EVA is not a separation and never gets a Rewind Point.
        /// A player who regrets an EVA uses F9 or Discard.
        /// </summary>
        internal static bool IsReFlySplitType(BranchPointType type)
        {
            return type != BranchPointType.EVA;
        }

        /// <summary>
        /// Public entry point. Validates scene, builds the RP stub, wires it into
        /// <see cref="ParsekScenario.RewindPoints"/> + <see cref="BranchPoint.RewindPointId"/>,
        /// and schedules the deferred capture coroutine. Returns the RP on success
        /// or null on scene-guard failure / invalid scenario.
        /// </summary>
        internal static RewindPoint Begin(
            BranchPoint branchPoint,
            List<ChildSlot> childSlots,
            List<uint> controllableChildPids)
        {
            return Begin(branchPoint, childSlots, controllableChildPids, context: null);
        }

        internal static RewindPoint Begin(
            BranchPoint branchPoint,
            List<ChildSlot> childSlots,
            List<uint> controllableChildPids,
            RewindPointAuthorContext context)
        {
            if (branchPoint == null)
            {
                ParsekLog.Warn("RewindSave", "Begin: branchPoint is null");
                return null;
            }
            // Re-Fly is for vessel separations only (owner ruling 2026-09-27).
            // Every authoring path funnels through here, so the split-type gate
            // lives in this one place rather than at each call site.
            if (!IsReFlySplitType(branchPoint.Type))
            {
                ParsekLog.Info("Rewind",
                    $"Split type={branchPoint.Type}: no Rewind Point " +
                    $"(Re-Fly is for vessel separations only) bp={branchPoint.Id}");
                return null;
            }
            if (childSlots == null || childSlots.Count == 0)
            {
                ParsekLog.Warn("RewindSave",
                    $"Begin: childSlots is null/empty for bp={branchPoint.Id}");
                return null;
            }

            // Scene guard (§6.1, §7.27). A scene-level check here catches KSC /
            // tracking-station / editor invocations synchronously. The deferred
            // coroutine re-checks to cover mid-frame transitions.
            GameScenes scene = HighLogic.LoadedScene;
            if (scene != GameScenes.FLIGHT)
            {
                ParsekLog.Warn("RewindSave", $"Aborted: scene={scene}");
                return null;
            }

            ParsekScenario scenario = ParsekScenario.Instance;
            // Bypass Unity.Object's overloaded == null: MonoBehaviour instances
            // installed via SetInstanceForTesting don't have a native side, so
            // `scenario == null` returns true even though the reference is live.
            if (object.ReferenceEquals(null, scenario))
            {
                ParsekLog.Warn("RewindSave",
                    $"Aborted: no live ParsekScenario instance (bp={branchPoint.Id})");
                return null;
            }

            double ut = 0.0;
            try { ut = Planetarium.GetUniversalTime(); }
            catch { /* Planetarium may not be available in tests */ }

            string rpId = "rp_" + Guid.NewGuid().ToString("N");

            // Defensive: validate rpId so the later BuildRewindPointRelativePath call
            // will not return null. Guid.ToString("N") is always safe, but logging the
            // assumption up-front makes a future mutation visible.
            if (!RecordingPaths.ValidateRecordingId(rpId))
            {
                ParsekLog.Error("RewindSave",
                    $"Begin: generated rpId '{rpId}' fails validation (this is a bug)");
                return null;
            }

            // Finalize the context before the RP is built so focus-slot
            // capture can use the same injected flight-globals provider and
            // recording resolver as the deferred PID-map population.
            var ctx = context ?? new RewindPointAuthorContext();
            if (ctx.FlightGlobals == null) ctx.FlightGlobals = FlightGlobalsProvider.Default;
            if (ctx.SaveAction == null) ctx.SaveAction = DefaultSaveAction;
            if (ctx.ScenePathsProvider == null) ctx.ScenePathsProvider = DefaultScenePaths.Instance;
            if (ctx.TimeWarp == null) ctx.TimeWarp = DefaultTimeWarpProvider.Instance;
            if (ctx.Scenario == null) ctx.Scenario = scenario;
            if (ctx.SaveRootProvider == null) ctx.SaveRootProvider = DefaultSaveRootProvider.Instance;

            var rp = new RewindPoint
            {
                RewindPointId = rpId,
                BranchPointId = branchPoint.Id,
                UT = ut,
                CreatedRealTime = DateTime.UtcNow.ToString("o"),
                QuicksaveFilename = $"Parsek/RewindPoints/{rpId}.sfs",
                ChildSlots = childSlots,
                FocusSlotIndex = ResolveFocusSlotIndex(childSlots, ctx.RecordingResolver, ctx.FlightGlobals),
                SessionProvisional = true,
                Corrupted = false,
                // If a re-fly session is active, the RP is speculative within that session context.
                CreatingSessionId = scenario.ActiveReFlySessionMarker?.SessionId,
                PidSlotMap = new Dictionary<uint, int>(),
                RootPartPidMap = new Dictionary<uint, int>()
            };

            // Synchronous wiring: the RP must be in ParsekScenario.RewindPoints
            // and the BranchPoint must carry its id BEFORE the deferred frame so
            // that an OnSave triggered mid-coroutine captures the in-progress RP
            // (§6.1 atomicity note; §7.27 + §7.19 / §10.1 observability).
            if (scenario.RewindPoints == null)
                scenario.RewindPoints = new List<RewindPoint>();
            scenario.RewindPoints.Add(rp);
            branchPoint.RewindPointId = rpId;

            ParsekLog.Info("Rewind",
                $"RewindPoint begin: rp={rpId} bp={branchPoint.Id} slots={childSlots.Count} " +
                $"controllablePids={(controllableChildPids?.Count ?? 0)} " +
                $"focusSlot={rp.FocusSlotIndex} " +
                $"ut={ut.ToString("F2", CultureInfo.InvariantCulture)}");

            // Test seam: run deferred body synchronously when tests have installed a hook.
            if (SyncRunForTesting != null)
            {
                try { SyncRunForTesting(rp, ctx); }
                catch (Exception ex)
                {
                    ParsekLog.Error("RewindSave",
                        $"SyncRunForTesting threw for rp={rpId}: {ex.Message}");
                }
                return rp;
            }

            RegisterPendingWrite(scenario, rp, branchPoint, ctx);
            scenario.StartCoroutine(RunDeferred(rp, branchPoint, ctx));
            return rp;
        }

        /// <summary>What a scene exit does with a rewind point whose deferred write has not run.</summary>
        internal enum PendingWriteAction
        {
            /// <summary>Write the quicksave now: the flight is still loaded.</summary>
            WriteNow,
            /// <summary>The flight is gone: roll the synchronous wiring back, as the coroutine would.</summary>
            RollBack,
            /// <summary>Nothing to do: already written or rolled back, or no longer listed.</summary>
            Skip,
        }

        /// <summary>
        /// Pure: the scene-exit decision for one pending write. A settled entry, or a point
        /// no longer in the scenario's list (reaped or rolled back elsewhere), is skipped;
        /// otherwise the write runs now while the scene is still FLIGHT and rolls back
        /// otherwise (the deferred coroutine's own scene guard).
        /// </summary>
        internal static PendingWriteAction DecidePendingWriteAtSceneExit(
            bool settled, bool stillListed, GameScenes loadedScene)
        {
            if (settled || !stillListed)
                return PendingWriteAction.Skip;
            return loadedScene == GameScenes.FLIGHT
                ? PendingWriteAction.WriteNow
                : PendingWriteAction.RollBack;
        }

        /// <summary>
        /// Records <paramref name="ctx"/> as the pending deferred write of <paramref name="rp"/>
        /// on the scenario that runs its coroutine, so a scene exit inside the deferred frame
        /// can write it before stock destroys that scenario (and the coroutine with it). The
        /// context is per Begin call, so it carries the write's own state.
        /// </summary>
        internal static void RegisterPendingWrite(
            ParsekScenario scenario, RewindPoint rp, BranchPoint branchPoint, RewindPointAuthorContext ctx)
        {
            if (object.ReferenceEquals(null, scenario) || rp == null || ctx == null)
                return;
            ctx.DeferredRewindPoint = rp;
            ctx.DeferredBranchPoint = branchPoint;
            ctx.DeferredWriteSettled = false;
            if (scenario.PendingRewindPointWrites == null)
                scenario.PendingRewindPointWrites = new List<RewindPointAuthorContext>();
            scenario.PendingRewindPointWrites.Add(ctx);
        }

        /// <summary>
        /// Takes <paramref name="rp"/>'s entry off the scenario's pending list. False when
        /// the entry was settled by an earlier scene-exit write or rollback (the coroutine
        /// must not write it twice); true otherwise, including when no entry exists.
        /// </summary>
        internal static bool TryClaimPendingWrite(ParsekScenario scenario, RewindPoint rp)
        {
            if (object.ReferenceEquals(null, scenario) || scenario.PendingRewindPointWrites == null || rp == null)
                return true;
            var list = scenario.PendingRewindPointWrites;
            for (int i = list.Count - 1; i >= 0; i--)
            {
                var entry = list[i];
                if (entry == null || !ReferenceEquals(entry.DeferredRewindPoint, rp)) continue;
                list.RemoveAt(i);
                return !entry.DeferredWriteSettled;
            }
            return true;
        }

        /// <summary>
        /// Runs, now, every deferred rewind-point write still pending on
        /// <paramref name="scenario"/>. Called when the flight scene is about to go
        /// (<c>onGameSceneLoadRequested</c>, before stock's <c>ScenarioRunner</c> destroys
        /// the scenario and with it the one-frame coroutine): a separation flushed by the
        /// scene-exit save or the exit's own flush otherwise loses its quicksave, and its
        /// rewind point with it. Not called from inside <c>OnSave</c>: the write is a stock
        /// <c>GamePersistence.SaveGame</c>, which would re-enter every scenario's
        /// <c>OnSave</c>. Returns the number written.
        /// </summary>
        internal static int CompletePendingWritesBeforeSceneExit(ParsekScenario scenario, string reason)
        {
            if (object.ReferenceEquals(null, scenario) || scenario.PendingRewindPointWrites == null)
                return 0;
            var list = scenario.PendingRewindPointWrites;
            if (list.Count == 0)
                return 0;

            GameScenes loadedScene = HighLogic.LoadedScene;
            int written = 0;
            int rolledBack = 0;
            int skipped = 0;
            // Snapshot: the write runs a stock save, which runs OnSave; nothing there adds an
            // entry today, but the walk must not depend on that.
            var entries = new List<RewindPointAuthorContext>(list);
            for (int i = 0; i < entries.Count; i++)
            {
                var entry = entries[i];
                if (entry == null) continue;
                RewindPoint rp = entry.DeferredRewindPoint;
                bool stillListed = scenario.RewindPoints != null && rp != null
                    && scenario.RewindPoints.Contains(rp);
                var action = DecidePendingWriteAtSceneExit(entry.DeferredWriteSettled, stillListed, loadedScene);
                entry.DeferredWriteSettled = true;
                if (action == PendingWriteAction.Skip)
                {
                    skipped++;
                    continue;
                }

                if (action == PendingWriteAction.RollBack)
                {
                    ParsekLog.Warn("RewindSave",
                        $"Aborted before the deferred frame: rp={rp.RewindPointId} " +
                        $"scene={loadedScene} ({reason ?? "scene exit"})");
                    RollbackBegin(rp, entry.DeferredBranchPoint, scenario);
                    rolledBack++;
                    continue;
                }

                ParsekLog.Info("RewindSave",
                    $"Writing rp={rp.RewindPointId} now: the scene is leaving before its deferred frame " +
                    $"({reason ?? "scene exit"})");
                ExecuteDeferredBody(rp, entry.DeferredBranchPoint, entry);
                written++;
            }

            ParsekLog.Info("RewindSave",
                $"Pending rewind-point writes completed before scene exit ({reason ?? "scene exit"}): " +
                $"written={written.ToString(CultureInfo.InvariantCulture)} " +
                $"rolledBack={rolledBack.ToString(CultureInfo.InvariantCulture)} " +
                $"skipped={skipped.ToString(CultureInfo.InvariantCulture)}");
            return written;
        }

        /// <summary>
        /// Called from <c>ParsekScenario.OnDestroy</c>: a pending write still unsettled
        /// here will never run (its coroutine dies with the instance). The point is left
        /// as it is, so the next load's missing-quicksave sweep concludes its slots and
        /// reaps it; this only makes the loss visible. Returns the number reported.
        /// </summary>
        internal static int ReportUnwrittenPendingWritesAtDestroy(ParsekScenario scenario)
        {
            if (object.ReferenceEquals(null, scenario) || scenario.PendingRewindPointWrites == null)
                return 0;
            int reported = 0;
            var list = scenario.PendingRewindPointWrites;
            for (int i = 0; i < list.Count; i++)
            {
                var entry = list[i];
                if (entry == null || entry.DeferredWriteSettled) continue;
                entry.DeferredWriteSettled = true;
                reported++;
                ParsekLog.Warn("RewindSave",
                    $"Deferred write never ran: rp={entry.DeferredRewindPoint?.RewindPointId ?? "<null>"} - the scenario was " +
                    "destroyed before its frame; the next load's sweep drops the point");
            }
            list.Clear();
            return reported;
        }

        /// <summary>
        /// Deferred capture coroutine. Re-checks scene, captures PID maps from live
        /// vessels, drops high warp, executes stock save + atomic move, restores warp.
        /// Never throws: all failures land as Warn/Error logs and RP field updates.
        /// </summary>
        internal static IEnumerator RunDeferred(
            RewindPoint rp,
            BranchPoint branchPoint,
            RewindPointAuthorContext ctx)
        {
            yield return null; // one-frame defer (§6.1 deferred quicksave)

            // A scene exit inside the deferred frame may already have written (or rolled
            // back) this point (CompletePendingWritesBeforeSceneExit).
            if (!TryClaimPendingWrite(ctx?.Scenario, rp))
            {
                ParsekLog.Verbose("RewindSave",
                    $"Deferred frame: rp={rp?.RewindPointId ?? "<null>"} already settled before the scene exit");
                yield break;
            }

            // Re-check scene guard: if the player quit to KSC / reverted between
            // Begin and the deferred frame, roll back the synchronous wiring.
            GameScenes scene = HighLogic.LoadedScene;
            if (scene != GameScenes.FLIGHT)
            {
                ParsekLog.Warn("RewindSave", $"Aborted mid-coroutine: scene={scene}");
                RollbackBegin(rp, branchPoint, ctx.Scenario);
                yield break;
            }

            ExecuteDeferredBody(rp, branchPoint, ctx);
        }

        /// <summary>
        /// The deferred body factored out of the coroutine so unit tests can drive
        /// it without running a Unity coroutine scheduler. Handles PID map capture,
        /// warp drop/restore (finally), save, and atomic move.
        /// </summary>
        internal static void ExecuteDeferredBody(
            RewindPoint rp,
            BranchPoint branchPoint,
            RewindPointAuthorContext ctx)
        {
            if (rp == null)
            {
                ParsekLog.Warn("RewindSave", "ExecuteDeferredBody: rp is null");
                return;
            }
            ctx = ctx ?? new RewindPointAuthorContext();
            var flightGlobals = ctx.FlightGlobals ?? FlightGlobalsProvider.Default;
            var save = ctx.SaveAction ?? DefaultSaveAction;
            var paths = ctx.ScenePathsProvider ?? DefaultScenePaths.Instance;
            var warp = ctx.TimeWarp ?? DefaultTimeWarpProvider.Instance;
            var saveRoot = ctx.SaveRootProvider ?? DefaultSaveRootProvider.Instance;

            int priorWarpRate = warp.GetCurrentRateIndex();
            bool warpDropped = false;
            if (priorWarpRate > 1)
            {
                warp.SetRate(0, instant: true);
                warpDropped = true;
                ParsekLog.Info("RewindSave",
                    $"Warp dropped from {priorWarpRate} to 0 for rp={rp.RewindPointId}");
            }

            try
            {
                // NOTE: PID maps are populated BEFORE the save delegate runs, not after as in design §6.1 step 5.
                // Functionally equivalent — both happen inside the same try/finally; vessels can't mutate
                // between these two synchronous steps. Kept in this order for clarity and to tolerate a save
                // failure without losing the live-vessel correlation.
                //
                // [ERS-exempt] RP capture matches live vessels to committed child slots
                // by raw PID correlation. Populating PidSlotMap / RootPartPidMap is a
                // setup-time operation that needs the untombstoned VesselPersistentId
                // of each child slot's origin recording to correlate against live
                // vessels. ERS walks would filter by supersede visibility, which does
                // not exist yet at Phase 4's speculative-RP creation time (§5.1).
                int populated = 0;
                int disabled = 0;
                if (rp.ChildSlots != null)
                {
                    for (int i = 0; i < rp.ChildSlots.Count; i++)
                    {
                        var slot = rp.ChildSlots[i];
                        if (slot == null) continue;
                        uint? pid = ResolveSlotVesselPid(slot, ctx.RecordingResolver);
                        VesselSnapshot snapshot = default;
                        bool hasSnapshot = false;
                        if (pid.HasValue)
                            hasSnapshot = flightGlobals.TryGetVesselSnapshot(pid.Value, out snapshot);

                        if (!hasSnapshot)
                        {
                            slot.Disabled = true;
                            slot.DisabledReason = "no-live-vessel";
                            disabled++;
                            ParsekLog.Warn("Rewind",
                                $"Slot {i} disabled: no live vessel for rec={slot.OriginChildRecordingId ?? "(null)"} " +
                                $"(rp={rp.RewindPointId})");
                            continue;
                        }

                        rp.PidSlotMap[snapshot.VesselPersistentId] = slot.SlotIndex;
                        if (snapshot.HasRootPart)
                            rp.RootPartPidMap[snapshot.RootPartPersistentId] = slot.SlotIndex;
                        else
                        {
                            ParsekLog.Warn("Rewind",
                                $"Slot {i}: live vessel pid={snapshot.VesselPersistentId} has no rootPart; " +
                                $"RootPartPidMap entry skipped (rp={rp.RewindPointId})");
                        }
                        populated++;
                    }
                }

                int totalSlots = rp.ChildSlots?.Count ?? 0;
                ParsekLog.Info("Rewind",
                    $"RewindPoint slot capture: rp={rp.RewindPointId} " +
                    $"populated={populated}/{totalSlots} disabled={disabled}");

                if (populated == 0 && totalSlots > 0)
                {
                    rp.Corrupted = true;
                    ParsekLog.Warn("Rewind",
                        $"All slots disabled; RP unusable (rp={rp.RewindPointId}). Keeping for diagnostic visibility.");
                    // Do NOT return — continue with the save so the on-disk quicksave
                    // also survives for diagnostic/manual recovery.
                }

                // Re-snapshot live Active contracts BEFORE the save, so the RP's own .sfs
                // carries the rows and the snapshot UT is exactly the quicksave UT.
                CaptureActiveContractSnapshots(rp, ctx);

                // Perform stock KSP save to a temporary filename in the save root.
                string tempName = $"Parsek_TempRP_{rp.RewindPointId}";
                string saveFolder = paths.GetSaveFolder();
                var sw = Stopwatch.StartNew();
                try
                {
                    // A side save: its OnSave stamp must not become the in-session canary's
                    // reference, or the next scene's reload of persistent.sfs reads as foreign.
                    string saveResult = ParsekScenario.RunSideSaveKeepingSaveStamp(
                        () => save(tempName, saveFolder), "rewind-point quicksave rp=" + rp.RewindPointId);
                    sw.Stop();
                    if (string.IsNullOrEmpty(saveResult))
                    {
                        ParsekLog.Error("RewindSave",
                            $"Failed rp={rp.RewindPointId} reason=SaveGame returned empty");
                        RollbackBegin(rp, branchPoint, ctx.Scenario);
                        return;
                    }
                }
                catch (Exception ex)
                {
                    sw.Stop();
                    ParsekLog.Error("RewindSave",
                        $"Failed rp={rp.RewindPointId} reason={ex.Message}");
                    RollbackBegin(rp, branchPoint, ctx.Scenario);
                    return;
                }

                // Resolve absolute src/dst and atomically move into the RewindPoints
                // subdirectory. EnsureRewindPointsDirectory creates it when needed.
                string destDir = paths.EnsureRewindPointsDirectory();
                if (string.IsNullOrEmpty(destDir))
                {
                    ParsekLog.Error("RewindSave",
                        $"Failed rp={rp.RewindPointId} reason=rewind-points-dir-unresolved");
                    RollbackBegin(rp, branchPoint, ctx.Scenario);
                    return;
                }

                string saveDir = saveRoot.GetSaveDirectory();
                string src = Path.Combine(saveDir, tempName + ".sfs");
                string dst = Path.Combine(destDir, rp.RewindPointId + ".sfs");

                var storeWatch = Stopwatch.StartNew();
                if (!TryStoreRootQuicksave(rp, src, dst, saveDir, tempName,
                        ctx.SlotRecordingLayoutResolver, out string writtenPath, out long bytes, out long rawBytes))
                {
                    RollbackBegin(rp, branchPoint, ctx.Scenario);
                    return;
                }
                storeWatch.Stop();

                string relPath = RecordingPaths.BuildRewindPointRelativePath(rp.RewindPointId) ?? dst;
                if (RewindFileContainer.IsCompressedPath(writtenPath))
                    relPath = RewindFileContainer.CompressedPathFor(relPath);
                var ic = CultureInfo.InvariantCulture;
                ParsekLog.Info("RewindSave",
                    $"Wrote rp={rp.RewindPointId} path={relPath} bytes={bytes.ToString(ic)} raw={rawBytes.ToString(ic)} " +
                    $"ms={sw.ElapsedMilliseconds.ToString(ic)} storeMs={storeWatch.ElapsedMilliseconds.ToString(ic)}");
            }
            finally
            {
                if (warpDropped)
                {
                    try
                    {
                        warp.SetRate(priorWarpRate, instant: true);
                        ParsekLog.Info("RewindSave",
                            $"Warp restored to {priorWarpRate} for rp={rp.RewindPointId}");
                    }
                    catch (Exception ex)
                    {
                        ParsekLog.Warn("RewindSave",
                            $"Warp restore to {priorWarpRate} failed for rp={rp.RewindPointId}: {ex.Message}");
                    }
                }
            }
        }

        /// <summary>
        /// Moves the root quicksave <paramref name="src"/> that <c>SaveGame</c> just wrote into
        /// <c>Parsek/RewindPoints</c> (design-recorder-format-step.md 8.6.3): compressed as
        /// <paramref name="dst"/> + <c>.gz</c> unless ruling R10 keeps the point plain
        /// (<see cref="RewindPointPlainRule"/>), then deletes the root copy and its
        /// <c>.loadmeta</c>. A failed compressed write falls back to today's plain move, so the
        /// point stays re-flyable on every build. Never overwrites: a file already standing
        /// under either stored name of <paramref name="dst"/> belongs to a point a save names,
        /// so the write is refused (Error) and the root copy is left to the first-load sweep.
        /// False when nothing was stored (the caller rolls the point back).
        /// </summary>
        internal static bool TryStoreRootQuicksave(
            RewindPoint rp, string src, string dst, string saveDir, string tempName,
            Func<string, int?> slotLayoutOf,
            out string writtenPath, out long storedBytes, out long rawBytes)
        {
            writtenPath = null;
            storedBytes = 0;
            rawBytes = 0;
            string rpId = rp?.RewindPointId ?? "<null>";

            string existing = RewindFileContainer.ResolveExisting(dst);
            if (existing != null)
            {
                ParsekLog.Error("RewindSave",
                    $"Failed rp={rpId} reason={RewindFileContainer.ReasonDestinationExists} " +
                    $"existing={Path.GetFileName(existing)} - not overwritten; the root copy is left to the first-load sweep");
                return false;
            }

            bool plain = RewindPointPlainRule.MustWritePlain(
                SlotOriginRecordingIds(rp), slotLayoutOf, out string plainReason, out int plainSlot, out string plainRec);
            if (plain)
            {
                ParsekLog.Info("RewindSave",
                    $"Rewind point kept plain: rp={rpId} reason={plainReason} " +
                    $"slot={plainSlot.ToString(CultureInfo.InvariantCulture)} rec={plainRec ?? "(none)"}");
            }
            else if (RewindFileContainer.TryWriteCompressedFromPlain(
                    src, dst, out RewindFileStats stats, out string failureReason))
            {
                writtenPath = RewindFileContainer.CompressedPathFor(dst);
                storedBytes = stats.StoredBytes;
                rawBytes = stats.RawBytes;
                try
                {
                    // The root copy SaveGame wrote; its compressed copy is now the point's file.
                    File.Delete(src);
                }
                catch (Exception ex)
                {
                    ParsekLog.Warn("RewindSave",
                        $"Root quicksave not deleted after its compressed copy rp={rpId}: {ex.Message} " +
                        "- left to the first-load sweep");
                }
                FileIOUtils.DeleteSaveSidecarLoadMeta(saveDir, tempName, "RewindSave");
                return true;
            }
            else
            {
                ParsekLog.Warn("RewindSave",
                    $"Rewind point compression failed ({failureReason}); kept plain: rp={rpId}");
            }

            try
            {
                FileIOUtils.SafeMove(src, dst, "RewindSave");
                writtenPath = dst;
                try { storedBytes = new FileInfo(dst).Length; } catch { /* best-effort */ }
                rawBytes = storedBytes;

                // SaveGame also wrote a .loadmeta sidecar next to the temp .sfs in the
                // save root; only the .sfs moves, so delete the orphan instead of leaving
                // it to litter the save folder.
                FileIOUtils.DeleteSaveSidecarLoadMeta(saveDir, tempName, "RewindSave");
                return true;
            }
            catch (Exception ex)
            {
                ParsekLog.Error("RewindSave",
                    $"Failed rp={rpId} reason=move:{ex.Message}");
                return false;
            }
        }

        /// <summary>
        /// The origin recording id of each of the point's <c>ChildSlots</c>, in list order,
        /// disabled slots included (null for a null slot): what ruling R10's
        /// <see cref="RewindPointPlainRule"/> reads. Null for a null point, which the rule reads
        /// as plain; an empty list for a point with no slot list.
        /// </summary>
        internal static List<string> SlotOriginRecordingIds(RewindPoint rp)
        {
            if (rp == null)
                return null;
            var ids = new List<string>();
            if (rp.ChildSlots == null)
                return ids;
            for (int i = 0; i < rp.ChildSlots.Count; i++)
                ids.Add(rp.ChildSlots[i]?.OriginChildRecordingId);
            return ids;
        }

        /// <summary>
        /// Builds a split's Re-Fly slots from its (vessel pid, recording) pairs, in pair order,
        /// skipping a null recording, a recording with no id and, when
        /// <paramref name="controllableFilter"/> is given, a pid it does not hold; and the
        /// context the deferred write reads: the slot pid resolver and the slot layout resolver
        /// (ruling R10), both from the recordings held at the split, so the write never looks
        /// a recording up in a tree.
        /// </summary>
        internal static List<ChildSlot> BuildSlotsFromRecordings(
            IReadOnlyList<(uint vesselPid, Recording rec)> pairs,
            ICollection<uint> controllableFilter,
            out RewindPointAuthorContext ctx)
        {
            var slots = new List<ChildSlot>();
            var recIdToPid = new Dictionary<string, uint>(StringComparer.Ordinal);
            var recIdToLayout = new Dictionary<string, int>(StringComparer.Ordinal);
            int slotIndex = 0;
            for (int i = 0; pairs != null && i < pairs.Count; i++)
            {
                var (pid, rec) = pairs[i];
                if (rec == null) continue;
                if (controllableFilter != null && !controllableFilter.Contains(pid)) continue;
                if (string.IsNullOrEmpty(rec.RecordingId)) continue;

                slots.Add(new ChildSlot
                {
                    SlotIndex = slotIndex++,
                    OriginChildRecordingId = rec.RecordingId,
                    Controllable = true,
                    Disabled = false,
                    DisabledReason = null
                });
                recIdToPid[rec.RecordingId] = pid;
                recIdToLayout[rec.RecordingId] = rec.RecordingFormatVersion;
            }

            ctx = new RewindPointAuthorContext
            {
                RecordingResolver = recId =>
                    recIdToPid.TryGetValue(recId ?? "", out var p) ? (uint?)p : null,
                SlotRecordingLayoutResolver = recId =>
                    recIdToLayout.TryGetValue(recId ?? "", out var layout) ? (int?)layout : null,
            };
            return slots;
        }

        /// <summary>
        /// Resolves the expected <c>Vessel.persistentId</c> for a child slot. Callers
        /// may inject <paramref name="resolver"/> (tests + contexts where the child
        /// recording is not yet in <c>CommittedRecordings</c>); otherwise the default
        /// walks <see cref="RecordingStore.CommittedRecordings"/>.
        /// </summary>
        internal static uint? ResolveSlotVesselPid(ChildSlot slot,
            Func<string, uint?> resolver)
        {
            if (slot == null) return null;
            string recId = slot.OriginChildRecordingId;
            if (string.IsNullOrEmpty(recId)) return null;

            if (resolver != null)
                return resolver(recId);

            // Default: scan committed recordings. At Phase 4's speculative-RP
            // creation time the child recording may not yet be in the committed
            // list (still in activeTree); callers should install a resolver that
            // checks the active tree first. Returning null here causes the slot
            // to be marked Disabled with reason "no-live-vessel", which is the
            // correct partial-failure behavior per §7.4.
            var list = RecordingStore.CommittedRecordings;
            if (list != null)
            {
                for (int i = 0; i < list.Count; i++)
                {
                    var rec = list[i];
                    if (rec == null) continue;
                    if (string.Equals(rec.RecordingId, recId, StringComparison.Ordinal))
                        return rec.VesselPersistentId;
                }
            }
            return null;
        }

        internal static int ResolveFocusSlotIndex(
            List<ChildSlot> childSlots,
            Func<string, uint?> resolver,
            IFlightGlobalsProvider flightGlobals)
        {
            if (childSlots == null || childSlots.Count == 0)
                return -1;
            if (flightGlobals == null)
                return -1;

            uint? activePid = flightGlobals.GetActiveVesselPid();
            if (!activePid.HasValue || activePid.Value == 0u)
                return -1;

            int firstMatch = -1;
            int matches = 0;
            for (int i = 0; i < childSlots.Count; i++)
            {
                var slot = childSlots[i];
                uint? slotPid = ResolveSlotVesselPid(slot, resolver);
                if (slotPid.HasValue && slotPid.Value == activePid.Value)
                {
                    if (firstMatch < 0)
                        firstMatch = i;
                    matches++;
                }
            }

            if (matches > 1)
            {
                ParsekLog.Verbose("Rewind",
                    $"ResolveFocusSlotIndex: activePid={activePid.Value} matched {matches} slots; " +
                    $"using first slot={firstMatch}");
            }

            if (firstMatch >= 0)
                return firstMatch;

            return -1;
        }

        private static void RollbackBegin(RewindPoint rp, BranchPoint branchPoint, ParsekScenario scenario)
        {
            // Use ReferenceEquals to bypass Unity.Object's overloaded == null:
            // a unit-test fixture installed via SetInstanceForTesting returns
            // null from scenario?.RewindPoints even when the reference is live.
            if (!object.ReferenceEquals(null, scenario) && scenario.RewindPoints != null && rp != null)
            {
                int removed = 0;
                for (int i = scenario.RewindPoints.Count - 1; i >= 0; i--)
                {
                    if (scenario.RewindPoints[i] == rp)
                    {
                        scenario.RewindPoints.RemoveAt(i);
                        removed++;
                    }
                }
                if (removed > 0)
                {
                    RecordingsTableUI.ClearRewindSlotCanInvokeLogState(rp.RewindPointId);
                    ParsekLog.Info("Rewind",
                        $"RewindPoint rolled back: rp={rp.RewindPointId} removals={removed}");
                }
            }
            if (branchPoint != null && rp != null
                && string.Equals(branchPoint.RewindPointId, rp.RewindPointId, StringComparison.Ordinal))
            {
                branchPoint.RewindPointId = null;
            }
        }

        /// <summary>
        /// One live Active contract's guid + serialized state, captured at RP time.
        /// </summary>
        internal struct ActiveContractCapture
        {
            public string Guid;
            public ConfigNode Node;
        }

        /// <summary>
        /// Re-snapshots every live Active contract into <see cref="GameStateStore"/> tagged
        /// with this RP's id and UT, so a later merge that tombstones one of them can
        /// reinstate it with the progress it actually had at the rewind point instead of
        /// rebuilding it from the zero-progress accept-time snapshot.
        ///
        /// <para>
        /// Runs inside the deferred body BEFORE the quicksave, so the snapshot UT is exactly
        /// the quicksave UT — the two cannot drift, because nothing advances the clock
        /// between them.
        /// </para>
        ///
        /// <para>
        /// <b>Where these rows actually live.</b> NOT in the RP's own <c>.sfs</c>: the RP
        /// quicksave runs <c>ParsekScenario.OnSave</c>, whose
        /// <c>PersistGameStateAndMilestones</c> writes only a <c>gameStateEventCount</c> value
        /// into the save node and pushes the store itself out through
        /// <c>GameStateStore.SaveEventFile</c>, which is SAVE-SCOPED
        /// (<c>&lt;save&gt;/Parsek/GameState/events.pgse</c>) and shared by every quicksave in
        /// the save. That is STRONGER than a per-.sfs copy for the cutoff-selection contract
        /// this feature depends on: <see cref="GameStateStore.GetContractSnapshotForPatch"/>
        /// picks a snapshot by RP-tagged UT against a cutoff, so every RP's snapshot has to be
        /// visible from whichever save is loaded, not only from the one .sfs it was taken
        /// alongside. The rows are reaped with their RP via
        /// <c>GameStateStore.PurgeContractSnapshotsForRewindPoint</c>, so the shared file does
        /// not grow without bound.
        /// </para>
        ///
        /// Per-contract try/catch mirrors the accept-time precedent: one contract whose
        /// <c>Save</c> throws must not cost the other contracts their snapshots.
        /// </summary>
        internal static void CaptureActiveContractSnapshots(
            RewindPoint rp, RewindPointAuthorContext ctx)
        {
            if (rp == null || string.IsNullOrEmpty(rp.RewindPointId))
                return;

            var source = ctx?.ActiveContractSource ?? DefaultActiveContractSource;
            List<ActiveContractCapture> captures;
            try
            {
                captures = source();
            }
            catch (Exception ex)
            {
                ParsekLog.Warn("RewindSave",
                    $"Contract re-snapshot enumeration threw for rp={rp.RewindPointId}: {ex.Message} " +
                    "— reinstatement falls back to accept-time snapshots");
                return;
            }

            if (captures == null || captures.Count == 0)
            {
                ParsekLog.Verbose("RewindSave",
                    $"Contract re-snapshot: no active contracts for rp={rp.RewindPointId}");
                return;
            }

            int stored = 0;
            int failed = 0;
            for (int i = 0; i < captures.Count; i++)
            {
                var capture = captures[i];
                if (string.IsNullOrEmpty(capture.Guid) || capture.Node == null)
                {
                    failed++;
                    continue;
                }
                try
                {
                    GameStateStore.AddContractSnapshotAtRp(
                        capture.Guid, capture.Node, rp.UT, rp.RewindPointId);
                    stored++;
                }
                catch (Exception ex)
                {
                    failed++;
                    ParsekLog.Warn("RewindSave",
                        $"Contract re-snapshot store failed for guid={capture.Guid} " +
                        $"rp={rp.RewindPointId}: {ex.Message}");
                }
            }

            ParsekLog.Info("RewindSave",
                $"Contract re-snapshot: rp={rp.RewindPointId} stored={stored} failed={failed} " +
                $"ut={rp.UT.ToString("R", CultureInfo.InvariantCulture)}");
        }

        // --- Default implementations of injected seams ---

        internal static readonly Func<string, string, string> DefaultSaveAction =
            (tempName, saveFolder) => GamePersistence.SaveGame(tempName, saveFolder, SaveMode.OVERWRITE);

        /// <summary>
        /// Enumerates every live Active contract and serializes it. Each contract's own
        /// <c>Save</c> is guarded so one bad contract cannot abort the sweep.
        /// </summary>
        internal static readonly Func<List<ActiveContractCapture>> DefaultActiveContractSource = () =>
        {
            var result = new List<ActiveContractCapture>();
            var system = Contracts.ContractSystem.Instance;
            if (system == null || system.Contracts == null)
                return result;

            for (int i = 0; i < system.Contracts.Count; i++)
            {
                var contract = system.Contracts[i];
                if (contract == null || contract.ContractState != Contracts.Contract.State.Active)
                    continue;

                string guid = contract.ContractGuid.ToString();
                try
                {
                    var node = new ConfigNode("CONTRACT");
                    contract.Save(node);
                    result.Add(new ActiveContractCapture { Guid = guid, Node = node });
                }
                catch (Exception ex)
                {
                    ParsekLog.Warn("RewindSave",
                        $"Contract re-snapshot: Save threw for guid={guid}: {ex.Message} — skipping");
                }
            }
            return result;
        };

        internal interface IScenePaths
        {
            string GetSaveFolder();
            string EnsureRewindPointsDirectory();
        }

        private sealed class DefaultScenePaths : IScenePaths
        {
            internal static readonly IScenePaths Instance = new DefaultScenePaths();
            public string GetSaveFolder() => HighLogic.SaveFolder ?? "";
            public string EnsureRewindPointsDirectory() => RecordingPaths.EnsureRewindPointsDirectory();
        }

        internal interface ITimeWarpProvider
        {
            int GetCurrentRateIndex();
            void SetRate(int rateIndex, bool instant);
        }

        private sealed class DefaultTimeWarpProvider : ITimeWarpProvider
        {
            internal static readonly ITimeWarpProvider Instance = new DefaultTimeWarpProvider();
            public int GetCurrentRateIndex()
            {
                try { return TimeWarp.CurrentRateIndex; }
                catch { return 0; }
            }
            public void SetRate(int rateIndex, bool instant)
            {
                try { TimeWarp.SetRate(rateIndex, instant); }
                catch (Exception ex)
                {
                    ParsekLog.Warn("RewindSave",
                        $"TimeWarp.SetRate({rateIndex}, instant={instant}) failed: {ex.Message}");
                }
            }
        }

        internal interface ISaveRootProvider
        {
            string GetSaveDirectory();
        }

        private sealed class DefaultSaveRootProvider : ISaveRootProvider
        {
            internal static readonly ISaveRootProvider Instance = new DefaultSaveRootProvider();
            public string GetSaveDirectory()
            {
                string root = KSPUtil.ApplicationRootPath ?? "";
                string saveFolder = HighLogic.SaveFolder ?? "";
                if (string.IsNullOrEmpty(root) || string.IsNullOrEmpty(saveFolder))
                    return "";
                return Path.GetFullPath(Path.Combine(root, "saves", saveFolder));
            }
        }
    }

    /// <summary>
    /// Bundle of injectable dependencies for <see cref="RewindPointAuthor"/>.
    /// Any field left null falls back to the default implementation that talks
    /// to KSP. Unit tests install mocks for <see cref="FlightGlobals"/>,
    /// <see cref="SaveAction"/>, <see cref="TimeWarp"/>, and the path / save-root
    /// providers to avoid Unity dependencies.
    /// </summary>
    internal sealed class RewindPointAuthorContext
    {
        public IFlightGlobalsProvider FlightGlobals;

        /// <summary>
        /// Resolver that returns the expected <c>Vessel.persistentId</c> for a
        /// given <c>ChildSlot.OriginChildRecordingId</c>. When null, the author
        /// falls back to scanning <see cref="RecordingStore.CommittedRecordings"/>.
        /// Callers at the flight-scene split site should pass a resolver that
        /// consults the active tree because freshly-created child recordings are
        /// not yet in the committed list.
        /// </summary>
        public Func<string, uint?> RecordingResolver;

        /// <summary>
        /// Resolver that returns the layout (<c>Recording.RecordingFormatVersion</c>) of a
        /// slot's <c>OriginChildRecordingId</c>, captured by the authoring site from the
        /// recordings it holds at the split (<see cref="RewindPointAuthor.BuildSlotsFromRecordings"/>).
        /// The deferred write reads it through <see cref="RewindPointPlainRule"/>:
        /// when null, nothing resolves and the point is written plain (ruling R10's safe side).
        /// </summary>
        public Func<string, int?> SlotRecordingLayoutResolver;

        /// <summary>
        /// Delegate that performs the stock KSP save and returns the save path
        /// string (empty/null = failure). Defaults to <c>GamePersistence.SaveGame</c>.
        /// </summary>
        public Func<string, string, string> SaveAction;

        public RewindPointAuthor.IScenePaths ScenePathsProvider;
        public RewindPointAuthor.ITimeWarpProvider TimeWarp;
        public RewindPointAuthor.ISaveRootProvider SaveRootProvider;

        /// <summary>
        /// Scenario instance to wire the RP into. Tests supply a fixture;
        /// production code relies on <c>ParsekScenario.Instance</c>, which
        /// <see cref="RewindPointAuthor.Begin"/> captures up-front.
        /// </summary>
        public ParsekScenario Scenario;

        /// <summary>
        /// Supplies the live Active contracts to re-snapshot at RP capture. When null the
        /// author walks <c>ContractSystem.Instance.Contracts</c>. Unit tests inject a list
        /// so the capture is drivable without the game runtime.
        /// </summary>
        public Func<List<RewindPointAuthor.ActiveContractCapture>> ActiveContractSource;

        /// <summary>
        /// The write this context was handed to <see cref="RewindPointAuthor.Begin"/> for, set
        /// when Begin schedules the deferred coroutine (one context per Begin call). Read by
        /// the scene-exit write and the coroutine, never persisted.
        /// </summary>
        internal RewindPoint DeferredRewindPoint;
        internal BranchPoint DeferredBranchPoint;

        /// <summary>True once the deferred write ran early at a scene exit or was rolled back:
        /// the coroutine then does nothing.</summary>
        internal bool DeferredWriteSettled;
    }
}
