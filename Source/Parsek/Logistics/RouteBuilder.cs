using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek.Logistics
{
    /// <summary>
    /// Pure constructor that turns an eligible <see cref="RouteAnalysisResult"/>
    /// plus the source <see cref="RecordingTree"/> and player-provided inputs
    /// (name, dispatch interval) into a fully populated <see cref="Route"/> ready
    /// for <see cref="RouteStore.AddRoute"/>. Used by the route creation dialog;
    /// kept pure so it is straightforward to unit test without spinning up a
    /// dialog or PopupDialog.
    /// </summary>
    /// <remarks>
    /// Logs every decision branch under the unified <c>Route</c> subsystem tag
    /// so the route subsystem's logs are co-located in <c>KSP.log</c> with the
    /// store, codec, analysis, dialog, and ledger module log sites.
    /// </remarks>
    internal static class RouteBuilder
    {
        private const string Tag = "Route";

        /// <summary>
        /// (M-MIS-5 P2b) Tolerance for the mid-tree-origin span check: the
        /// derived selection span must match [originUndock .. lastDock] within
        /// this many seconds. Loose enough to absorb a physics-frame of drift
        /// between the recorded window UTs and the composition edge UTs; a real
        /// mismatch (a pre-origin offshoot dragging the span start early) is
        /// minutes or more.
        /// </summary>
        internal const double OriginSpanMatchToleranceSeconds = 1.0;

        /// <summary>
        /// Player-controlled fields that the dialog collects before commit.
        /// Kept as a struct so call sites are explicit about what flows from
        /// the UI vs. what is derived from the analysis result.
        /// </summary>
        internal struct RouteCreationInputs
        {
            internal string Name;
            internal double DispatchIntervalSeconds;
        }

        /// <summary>
        /// Outcome of a build attempt. Exactly one of
        /// <see cref="Route"/> / <see cref="RejectReason"/> is populated.
        /// </summary>
        internal sealed class RouteBuildOutcome
        {
            internal Route Route;
            internal string RejectReason;
        }

        /// <summary>
        /// Build a <see cref="Route"/> from the analysis result, the source
        /// committed tree, and the player-provided inputs. <paramref name="idFactory"/>
        /// defaults to <see cref="Guid.NewGuid()"/> and exists so tests can seed
        /// a deterministic id (e.g. to exercise duplicate-id rejection paths in
        /// <see cref="RouteStore.AddRoute"/>).
        /// <paramref name="trim"/> names the loop start the analysis was made for
        /// (plan-route-loop-start-choice.md 2.1); null builds whatever start the
        /// analysis carries (Default for every untrimmed analysis), and a choice
        /// that disagrees with the analysis rejects <c>trim-choice-mismatch</c>.
        /// </summary>
        internal static RouteBuildOutcome BuildRoute(
            RouteAnalysisResult analysis,
            RecordingTree committedTree,
            RouteCreationInputs inputs,
            Game.Modes mode,
            Func<string> idFactory = null,
            RouteStatus initialStatus = RouteStatus.Active,
            bool allowIntervalBelowTransit = false,
            RouteTrimChoice trim = null)
        {
            if (analysis == null || !analysis.IsEligible)
            {
                string status = analysis != null
                    ? analysis.Status.ToString()
                    : "<null>";
                ParsekLog.Info(Tag,
                    $"BuildRoute rejected: source-no-longer-eligible status={status}");
                return new RouteBuildOutcome
                {
                    RejectReason = "source-no-longer-eligible"
                };
            }

            Recording source = analysis.SourceRecording;
            if (source == null)
            {
                ParsekLog.Info(Tag,
                    "BuildRoute rejected: source-no-longer-eligible status=Eligible source=<null>");
                return new RouteBuildOutcome
                {
                    RejectReason = "source-no-longer-eligible"
                };
            }

            // Origin info (launch-site for KSC, or the start-docked depot proof)
            // lives on the FIRST recording of the flight - the tree root - not on
            // the window-carrying merged child that analysis.SourceRecording
            // points at (that child started mid-flight at the dock, so it has no
            // launch site). Resolve the root recording for origin discovery; fall
            // back to the source recording when the tree has no resolvable root.
            Recording originRec = source;
            Recording rootRec = null;
            if (committedTree?.Recordings != null
                && !string.IsNullOrEmpty(committedTree.RootRecordingId)
                && committedTree.Recordings.TryGetValue(committedTree.RootRecordingId, out rootRec)
                && rootRec != null)
            {
                originRec = rootRec;
            }

            var ic = CultureInfo.InvariantCulture;

            if (trim != null && !TrimChoiceMatchesAnalysis(trim, analysis))
            {
                ParsekLog.Info(Tag,
                    $"BuildRoute rejected: trim-choice-mismatch source={source.RecordingId ?? "<none>"} " +
                    $"asked {RouteTrimChoice.Describe(trim)} analysis startKind={analysis.StartKind} " +
                    $"startWindow={analysis.StartWindowId ?? "<none>"} " +
                    $"endWindow={analysis.EndWindowId ?? "<none>"}");
                return new RouteBuildOutcome { RejectReason = "trim-choice-mismatch" };
            }
            bool isStopStart = analysis.StartKind == RouteStartKind.Stop;
            // A mining-site start (plan 2.4) begins at T, the first contributing
            // harvest window's open, which lies inside a recording: the backing
            // mission's span floor clips the carrier there.
            bool isHarvestStart = analysis.StartKind == RouteStartKind.Harvest;
            if (isHarvestStart && (committedTree == null || !analysis.IsHarvestOrigin
                || analysis.FirstHarvestWindow == null || !(analysis.HarvestStartUT > 0.0)))
            {
                ParsekLog.Info(Tag,
                    $"BuildRoute rejected: harvest-start-unresolvable source={source.RecordingId ?? "<none>"} " +
                    $"tree={(committedTree != null ? committedTree.Id ?? "<none>" : "<null>")} " +
                    $"harvestStartUT={analysis.HarvestStartUT.ToString("R", CultureInfo.InvariantCulture)}");
                return new RouteBuildOutcome { RejectReason = "harvest-start-unresolvable" };
            }

            // (CRE-4) Root-unresolvable reject. The route span is [root.StartUT ..
            // undockUT] and the loop clock's anchor / epoch is rootLaunchUT. When a
            // committed TREE is supplied but its RootRecordingId does NOT resolve to a
            // recording, we MUST NOT fall back to source.StartUT: source is the
            // window-carrying leaf, which started mid-flight at the DOCK, so
            // source.StartUT is the dock UT. Falling back would build a [dock..undock]
            // segment instead of [launch..undock] (a wrong-span route that mis-renders
            // and mis-clocks). Fail fast instead.
            //
            // The committedTree == null path is the legacy single-recording case: the
            // source recording IS the whole flight (its own root), so source.StartUT
            // genuinely IS the launch UT. That path stays valid (rootLaunchUT below
            // resolves to source.StartUT). Production always passes a non-null tree.
            if (committedTree != null && rootRec == null)
            {
                ParsekLog.Info(Tag,
                    $"BuildRoute rejected: root-recording-unresolvable source={source.RecordingId ?? "<none>"} " +
                    $"tree={committedTree.Id ?? "<none>"} " +
                    $"rootId={committedTree.RootRecordingId ?? "<none>"}");
                return new RouteBuildOutcome { RejectReason = "root-recording-unresolvable" };
            }

            // --- Backing-mission geometry (design §0; Phase 5). ---------------
            // The route renders as a looped Mission segment over the source tree's
            // [root.StartUT .. undockUT] path, NOT the leaf-only dock-child span.
            // Resolve the ROOT launch UT (NOT source.StartUT, which is the
            // mid-flight dock child) and the UNDOCK UT (from the connection
            // window). RouteBackingMission owns the interval-key + member-set
            // derivation (the geometry seam over the locked Missions composition).
            // When no tree was supplied (legacy single-recording path), the source IS
            // the root, so rootLaunchUT == source.StartUT.
            double rootLaunchUT = rootRec != null ? rootRec.StartUT : source.StartUT;

            // (M-MIS-5 P2b) Mid-tree docked-origin (shuttle) runs span from the
            // ORIGIN UNDOCK (OQ1 decision), not the tree-root launch: the route
            // renders and loops the transit leg only, and the pre-origin stretch
            // is start-trimmed via the excluded interval keys below. The analysis
            // classifier only resolves this shape with a committed tree; a
            // missing tree or origin window here means the inputs degraded
            // between analysis and build - fail fast, never fall back to a
            // launch-rooted span for a shape analysis accepted as mid-tree.
            bool isMidTreeOrigin = analysis.IsMidTreeDockedOrigin;
            if (isMidTreeOrigin
                && (committedTree == null || analysis.OriginConnectionWindow == null))
            {
                ParsekLog.Info(Tag,
                    $"BuildRoute rejected: origin-window-unresolvable source={source.RecordingId ?? "<none>"} " +
                    $"tree={(committedTree != null ? committedTree.Id ?? "<none>" : "<null>")} " +
                    $"originWindow={(analysis.OriginConnectionWindow != null ? analysis.OriginConnectionWindow.WindowId ?? "<none>" : "<null>")}");
                return new RouteBuildOutcome { RejectReason = "origin-window-unresolvable" };
            }
            double spanStartUT = isMidTreeOrigin
                ? analysis.OriginConnectionWindow.UndockUT
                : isHarvestStart ? analysis.HarvestStartUT : rootLaunchUT;

            // M4a (plan D4): resolve the ordered per-stop collection. A1 fills
            // analysis.Stops ascending by DockUT (single entry on a single-window
            // run, N on a multi-window run). The pure-logic RouteBuilder tests
            // construct analysis results with ONLY the scalar fields (no Stops
            // list), so fall back to a single synthesized stop mirroring the
            // scalar ConnectionWindow + manifests when Stops is null/empty. The
            // synthesized single stop is byte-identical to the pre-A2 single-stop
            // build (RANK-8). The LAST (max-DockUT) stop drives the route span.
            List<RouteAnalysisStop> analysisStops = ResolveAnalysisStops(analysis);
            int analysisStopCount = analysisStops.Count;
            RouteAnalysisStop lastAnalysisStop = analysisStops[analysisStopCount - 1];

            // The route segment renders [root launch .. DOCK] (playtest follow-up):
            // rendering STOPS at the docking moment, so the docked-together combined
            // vessel (the dock-merged child recording, which spans dock..undock) is
            // NOT rendered. The dock is a clean recording boundary (the transport's
            // solo recording ends at the couple; the merged child starts there), so
            // trimming the segment end to the dock excludes the combined vessel
            // exactly. The UNDOCK UT is kept only for the window-sanity check + logs.
            // M4a (D4): the route span keys on the LAST stop's dock/undock (the
            // run-end leg); for a single-stop route this is the same window as
            // pre-A2 (byte-identical).
            double undockUT = lastAnalysisStop.ConnectionWindow != null
                ? lastAnalysisStop.ConnectionWindow.UndockUT
                : double.NaN;
            double recordedDockUT = lastAnalysisStop.ConnectionWindow != null
                ? lastAnalysisStop.ConnectionWindow.DockUT
                : double.NaN;

            // (must-fix #3) Transit duration is the RENDERED span (DOCK - span
            // start; the span start is the root launch, or the origin undock on a
            // mid-tree docked-origin run), NOT the leaf-only
            // source.EndUT - source.StartUT and NOT the full launch-to-undock span.
            // Also the clamp reference for the DispatchInterval >= span pin below.
            double transitDuration = recordedDockUT - spanStartUT;

            // Backing-mission-unresolvable reject: the [spanStart..dock] window must
            // be finite and non-empty for the loop render + clock to work. The
            // undock must also be finite (used by the CRE-5 window-sanity check).
            if (double.IsNaN(recordedDockUT) || double.IsInfinity(recordedDockUT)
                || double.IsNaN(undockUT) || double.IsInfinity(undockUT)
                || double.IsNaN(spanStartUT) || double.IsInfinity(spanStartUT)
                || double.IsNaN(rootLaunchUT) || double.IsInfinity(rootLaunchUT)
                || transitDuration <= 0.0)
            {
                ParsekLog.Info(Tag,
                    $"BuildRoute rejected: backing-mission-unresolvable source={source.RecordingId ?? "<none>"} " +
                    $"tree={(committedTree != null ? committedTree.Id ?? "<none>" : "<null>")} " +
                    $"rootLaunchUT={rootLaunchUT.ToString("R", ic)} spanStartUT={spanStartUT.ToString("R", ic)} " +
                    $"dockUT={recordedDockUT.ToString("R", ic)} " +
                    $"undockUT={undockUT.ToString("R", ic)} span={transitDuration.ToString("R", ic)}");
                return new RouteBuildOutcome { RejectReason = "backing-mission-unresolvable" };
            }

            if (inputs.DispatchIntervalSeconds <= 0.0)
            {
                ParsekLog.Info(Tag,
                    $"BuildRoute rejected: interval-invalid interval={inputs.DispatchIntervalSeconds.ToString("R", ic)}");
                return new RouteBuildOutcome { RejectReason = "interval-invalid" };
            }

            // (must-fix #2) Clamp/require DispatchInterval >= backing-mission span so
            // the loop-clock CadenceSeconds == max(LoopIntervalSeconds, span) ==
            // DispatchInterval, and one crossing == one dispatch cycle (design 1.4
            // "minimum interval = chain duration"). When the player-entered interval
            // is below the span we CLAMP UP and Info-log (the legacy
            // allowIntervalBelowTransit flag, used by the debug/placeholder Create
            // Route path, now means "clamp instead of reject").
            double dispatchInterval = inputs.DispatchIntervalSeconds;
            if (dispatchInterval < transitDuration)
            {
                if (allowIntervalBelowTransit)
                {
                    ParsekLog.Info(Tag,
                        $"BuildRoute: interval below span -> clamped up entered={dispatchInterval.ToString("R", ic)} " +
                        $"span={transitDuration.ToString("R", ic)} (cadence pinned to span so one crossing == one cycle)");
                    dispatchInterval = transitDuration;
                }
                else
                {
                    ParsekLog.Info(Tag,
                        $"BuildRoute rejected: interval-below-transit interval={dispatchInterval.ToString("R", ic)} " +
                        $"transit={transitDuration.ToString("R", ic)}");
                    return new RouteBuildOutcome { RejectReason = "interval-below-transit" };
                }
            }

            // (Phase 6 / CRE-3) Cadence model: the player-facing dispatch cadence is
            // N x the run's natural period, which for a v0 SAME-BODY route IS the
            // span. Derive N by rounding the resolved interval to the nearest whole
            // multiple of the span, then RE-DERIVE interval = N x span so
            // DispatchInterval and CadenceMultiplier stay in LOCK-STEP (the UI later
            // recomputes the same way; one crossing == one cycle).
            //
            // (M5) On a RE-AIM inter-body route the derived interval is dead input
            // to the unit build (ApplyReaim discards it; the synodic cadence wins)
            // and N instead applies as the residual window modulo at the firing
            // path (RouteLoopClock.ResolveResidualCadence). The lock-step
            // derivation here still runs unchanged - it keeps N/interval coherent
            // for the flat fallback and the zero-drift minSpacing throttle.
            //
            // LOCK-STEP INTENT (CRE-3): this round-then-rederive deliberately SNAPS
            // any player-entered interval to the nearest whole-span multiple. A
            // sub-2x interval (e.g. 1.4 x span) rounds to N=1 and is rewritten back
            // DOWN to exactly span. That is correct, not a bug: the v0 contract is
            // whole-span cadence only, and N=1 == span is the minimum loop time. It
            // can NEVER shrink below span because the clamp above already guarantees
            // dispatchInterval >= span (so Round(>=1.0) >= 1) AND
            // Route.ClampCadenceMultiplier floors N at 1 explicitly. Both guards
            // preserve the one-crossing-per-cycle invariant.
            int cadenceMultiplier =
                Route.ClampCadenceMultiplier((int)System.Math.Round(dispatchInterval / transitDuration));
            // N >= 1 is guaranteed (ClampCadenceMultiplier floor), so the rederived
            // interval is always >= span: it never undercuts the rendered span.
            dispatchInterval = cadenceMultiplier * transitDuration;

            // (M-MIS-5 P2b) The origin window's carrier recording joins SourceRefs
            // exactly like the delivery leaf: it holds the origin binding
            // (endpoint proof + manifests) and must be revalidation-tracked even
            // though the docked origin stretch is not rendered.
            Recording originCarrier = isMidTreeOrigin ? analysis.OriginSourceRecording : null;
            BuildRouteSourceRefs(committedTree, source, recordedDockUT, rootLaunchUT, originCarrier,
                out List<RouteSourceRef> sourceRefs, out List<string> recordingIds);

            // Excluded interval keys for the backing-mission render trim. End at the
            // DOCK so the docked-together combined vessel (the merged child, which
            // starts at the dock) and everything after it are excluded from render.
            HashSet<string> excludedIntervalKeys = committedTree != null
                ? RouteBackingMission.ComputeExcludedIntervalKeys(committedTree, recordedDockUT, rootLaunchUT)
                : new HashSet<string>();

            // (M-MIS-5 P2b) Start-side trim: exclude everything ending at/before
            // the origin undock, then FAIL-CLOSED verify the selection's derived
            // span actually comes out as [originUndock .. lastDock]. Any odd
            // composition shape (a pre-origin offshoot branch outliving the
            // origin undock, or a transit leg living on a peeled line) rejects
            // here instead of building a wrong-span route.
            if (isMidTreeOrigin)
            {
                // The transport's leg out of the origin undock is drawn and the depot's
                // own leg is cut, whichever vessel kept the docked recording's name. A
                // stop start, and a Default start whose transport left as the peeled
                // child, also drop what separated from the carrier before the start and
                // the depot side of every undock before the last dock, read from the
                // tree, so a stop the clamp dropped is cut too (plan 2.5). Every other
                // Default start takes the plain rule. The auto-exclude re-derivation
                // reads the same helper.
                excludedIntervalKeys.UnionWith(
                    RouteBackingMission.ComputeOriginStartExcludedIntervalKeys(
                        committedTree, spanStartUT, recordedDockUT, isStopStart,
                        out string startUnresolved, out bool peeledTransport));
                if (startUnresolved != null)
                    return RejectStartTrimUnresolved(source, committedTree,
                        isStopStart ? "stop" : "origin-peeled-transport", startUnresolved,
                        excludedIntervalKeys.Count);
                if (!isStopStart)
                    excludedIntervalKeys.UnionWith(RouteBackingMission.ComputeDepotLegExcludedIntervalKeys(
                        committedTree, recordedDockUT, excludedIntervalKeys));
                bool spanResolved = RouteBackingMission.TryComputeSelectionSpan(
                    committedTree, excludedIntervalKeys,
                    out double selectionStartUT, out double selectionEndUT);
                if (!spanResolved
                    || Math.Abs(selectionStartUT - spanStartUT) > OriginSpanMatchToleranceSeconds
                    || Math.Abs(selectionEndUT - recordedDockUT) > OriginSpanMatchToleranceSeconds)
                {
                    ParsekLog.Info(Tag,
                        $"BuildRoute rejected: origin-span-mismatch source={source.RecordingId ?? "<none>"} " +
                        $"tree={committedTree.Id ?? "<none>"} " +
                        $"expectedStart={spanStartUT.ToString("R", ic)} expectedEnd={recordedDockUT.ToString("R", ic)} " +
                        $"derivedStart={(spanResolved ? selectionStartUT.ToString("R", ic) : "<none>")} " +
                        $"derivedEnd={(spanResolved ? selectionEndUT.ToString("R", ic) : "<none>")} " +
                        $"excludedKeys={excludedIntervalKeys.Count.ToString(ic)} " +
                        $"peeledTransport={(peeledTransport ? "1" : "0")}");
                    return new RouteBuildOutcome { RejectReason = "origin-span-mismatch" };
                }
            }

            else if (!isHarvestStart && committedTree != null
                && !RouteAnalysisEngine.IsKscOriginRecording(originRec)
                && RouteAnalysisEngine.HasDockedOriginProof(originRec))
            {
                // The flight starts docked at its depot, and nothing below holds a one-stop
                // run's loop to its dock: the depot's own leg goes here.
                excludedIntervalKeys.UnionWith(RouteBackingMission.ComputeDepotLegExcludedIntervalKeys(
                    committedTree, recordedDockUT, excludedIntervalKeys));
            }

            if (isHarvestStart)
            {
                excludedIntervalKeys.UnionWith(
                    RouteBackingMission.ComputeHarvestStartExcludedIntervalKeys(
                        committedTree, spanStartUT,
                        new List<string> { (lastAnalysisStop.SourceRecording ?? source).RecordingId },
                        recordedDockUT, out string harvestUnresolved));
                // The span check below is one-sided on the start, so a set the trim
                // cannot vouch for (no carrier, an undock whose depot side cannot be
                // told apart) would build and draw a depot on top of the live one.
                if (harvestUnresolved != null)
                    return RejectStartTrimUnresolved(source, committedTree, "harvest", harvestUnresolved,
                        excludedIntervalKeys.Count);
                // The carrier interval that straddles T starts before it (the
                // floor clips it), so the derived start may only be earlier.
                bool spanResolved = RouteBackingMission.TryComputeSelectionSpan(
                    committedTree, excludedIntervalKeys,
                    out double selectionStartUT, out double selectionEndUT);
                if (!spanResolved
                    || selectionStartUT > spanStartUT + OriginSpanMatchToleranceSeconds
                    || Math.Abs(selectionEndUT - recordedDockUT) > OriginSpanMatchToleranceSeconds)
                {
                    ParsekLog.Info(Tag,
                        $"BuildRoute rejected: harvest-span-mismatch source={source.RecordingId ?? "<none>"} " +
                        $"tree={committedTree.Id ?? "<none>"} " +
                        $"expectedStart<={spanStartUT.ToString("R", ic)} expectedEnd={recordedDockUT.ToString("R", ic)} " +
                        $"derivedStart={(spanResolved ? selectionStartUT.ToString("R", ic) : "<none>")} " +
                        $"derivedEnd={(spanResolved ? selectionEndUT.ToString("R", ic) : "<none>")} " +
                        $"excludedKeys={excludedIntervalKeys.Count.ToString(ic)}");
                    return new RouteBuildOutcome { RejectReason = "harvest-span-mismatch" };
                }
            }

            // The two checks above hold the span to both ends. A launch-rooted run keeps
            // whatever its dropped stages recorded, so its span may run past the last dock;
            // with two or more stops it must still reach every dock, because a stop outside
            // the span owes nothing and the run counts as complete without it: cargo taken
            // on at an earlier stop would never arrive. A tree the composition cannot
            // describe has no excluded keys and renders whole.
            if (!isMidTreeOrigin && !isHarvestStart && analysisStopCount > 1
                && excludedIntervalKeys.Count > 0)
            {
                bool spanResolved = RouteBackingMission.TryComputeSelectionSpan(
                    committedTree, excludedIntervalKeys,
                    out double selectionStartUT, out double selectionEndUT);
                if (!spanResolved
                    || selectionStartUT > analysisStops[0].DockUT + OriginSpanMatchToleranceSeconds
                    || selectionEndUT < recordedDockUT - OriginSpanMatchToleranceSeconds)
                {
                    ParsekLog.Info(Tag,
                        $"BuildRoute rejected: origin-span-mismatch (a stop is outside the loop) " +
                        $"source={source.RecordingId ?? "<none>"} tree={committedTree.Id ?? "<none>"} " +
                        $"stops={analysisStopCount.ToString(ic)} " +
                        $"firstDock={analysisStops[0].DockUT.ToString("R", ic)} lastDock={recordedDockUT.ToString("R", ic)} " +
                        $"derivedStart={(spanResolved ? selectionStartUT.ToString("R", ic) : "<none>")} " +
                        $"derivedEnd={(spanResolved ? selectionEndUT.ToString("R", ic) : "<none>")} " +
                        $"excludedKeys={excludedIntervalKeys.Count.ToString(ic)}");
                    return new RouteBuildOutcome { RejectReason = "origin-span-mismatch" };
                }
            }

            if (TryResolveRouteOrigin(analysis, source, originRec, isStopStart || isHarvestStart,
                    out RouteEndpoint origin, out string originLabel,
                    out bool isKscOrigin, out bool isHarvestOrigin,
                    out bool isPickupOrigin) is { } originReject)
            {
                return originReject;
            }

            // M4a (plan D4): build N ordered stops, one per analysis stop (ordered
            // ascending by DockUT in A1). Defensively copy manifests so later store
            // mutations don't reach back into the analysis result.
            //
            // Byte-identity gate (D4 / RANK-8, critical). A SINGLE-stop route MUST
            // serialize byte-identically to the pre-A2 build:
            //   - DeliveryOffsetSeconds is consumed ONLY by the codec (NOT at fire
            //     time - ResolveCycleStop / PendingDeliveryUT do not read it; the
            //     loop fires on the recorded dock PHASE via the loop clock). So its
            //     derivation is GATED to N>1; a single-stop route keeps the 0.0
            //     placeholder exactly as the pre-A2 build set it.
            //   - SegmentIndexBefore: a single-stop route keeps the placeholder 0
            //     exactly as before (matching index resolution on the anchor source
            //     would also land 0 in practice, but pinning it to the placeholder
            //     keeps the single-stop bytes provably unchanged).
            //   - The per-stop RecordedDockUT / LastFiredCycleIndex are GATED to
            //     N>1: a single-stop route leaves them at -1.0 / -1, so the codec
            //     omits both keys (sparse) and the bytes are identical.
            bool isMultiStop = analysisStopCount > 1;
            var stops = new List<RouteStop>(analysisStopCount);
            for (int i = 0; i < analysisStopCount; i++)
            {
                RouteAnalysisStop a = analysisStops[i];
                RouteConnectionWindow window = a.ConnectionWindow;

                // SegmentIndexBefore: best-effort index of the stop's source
                // recording in route.RecordingIds (the member-recording whose
                // completion triggers the stop). -1 when not resolvable. Single-stop
                // keeps the byte-identical placeholder 0 (gated below).
                int segmentIndexBefore = 0;
                double deliveryOffsetSeconds = 0.0;
                double stopRecordedDockUT = -1.0;
                if (isMultiStop)
                {
                    segmentIndexBefore = ResolveSegmentIndexBefore(recordingIds, a.SourceRecording);
                    // The scheduler/display projection per design 6.2 (the actual
                    // per-window firing keys on each window's DockUT through the
                    // loop clock, Phase A3 - NOT this offset). Offsets are
                    // span-start-relative (the origin undock on a mid-tree run).
                    deliveryOffsetSeconds = a.DockUT - spanStartUT;
                    // The per-stop firing phase (OQ3/D5; read at fire time in A3).
                    stopRecordedDockUT = a.DockUT;
                }

                stops.Add(new RouteStop
                {
                    Endpoint = window.EndpointAtDock.Value,
                    ConnectionKind = window.TransferKind,
                    DeliveryManifest = a.ResourceDeliveryManifest != null
                        ? new Dictionary<string, double>(a.ResourceDeliveryManifest)
                        : new Dictionary<string, double>(),
                    InventoryDeliveryManifest = a.InventoryDeliveryManifest != null
                        ? new List<InventoryPayloadItem>(a.InventoryDeliveryManifest)
                        : new List<InventoryPayloadItem>(),
                    // M3 pickup direction (plan D8): the analysis load manifest is
                    // the resource cargo that flowed FROM the endpoint ONTO the
                    // transport across the window (the sign-flip mirror of delivery).
                    // Defensively copy. Null when the window carried no resource
                    // pickup -> the codec omits the PICKUP_MANIFEST node.
                    PickupManifest = a.ResourceLoadManifest != null
                        ? new Dictionary<string, double>(a.ResourceLoadManifest)
                        : null,
                    // M3 inventory pickup (plan D7/D8): the analysis inventory load
                    // manifest is the stored-part cargo loaded FROM the endpoint
                    // ONTO the transport (identity carried intact). Deep-copy so
                    // store mutations cannot reach back into the analysis result
                    // (the items carry mutable StoredPartSnapshot ConfigNodes). Null
                    // when the window carried no inventory pickup -> the codec omits
                    // the INVENTORY_PICKUP_MANIFEST node.
                    InventoryPickupManifest = a.InventoryLoadManifest != null
                        ? RouteProofMetadata.CloneInventoryPayloadItems(a.InventoryLoadManifest)
                        : null,
                    SegmentIndexBefore = segmentIndexBefore,
                    DeliveryOffsetSeconds = deliveryOffsetSeconds,
                    RecordedDockUT = stopRecordedDockUT
                    // LastFiredCycleIndex left at its -1 default (A3 wires firing).
                });
            }

            string routeId = (idFactory ?? DefaultIdFactory)();
            // The production funnel (RouteCreationService) resolves the mission-name default
            // before this call; the from/to form only names a direct caller's unnamed route.
            string routeName = !string.IsNullOrEmpty(inputs.Name)
                ? inputs.Name
                : RouteCreationFormatters.GenerateDefaultRouteName(analysis, committedTree);

            BuildRouteCostManifests(analysis, isHarvestOrigin, isPickupOrigin, isKscOrigin, isStopStart, ic,
                out Dictionary<string, double> costManifest,
                out List<InventoryPayloadItem> inventoryCostManifest);

            // Loop-clock dock binding: recordedDockUT (computed above as the route
            // segment END) is the UT the loop clock crosses each cycle to fire
            // delivery (Phase 4); with the [launch..dock] segment it equals spanEnd.
            // LoopAnchorUT is set here only when the route is created ACTIVE (the
            // dialog path); the Paused->Activate path sets it in
            // RouteOrchestrator.TryActivate.

            // (CRE-5) Validate the recorded dock UT lies strictly inside the source
            // [spanStartUT .. undockUT] window: the dock must come AFTER the span
            // start (the root launch, or the origin undock on a mid-tree run - a
            // non-empty rendered [spanStart..dock] segment) and BEFORE undock (a
            // well-formed dock/undock pair). A malformed window (NaN dock,
            // dock <= spanStart, or dock >= undock) would build a route whose loop
            // clock can never fire a crossing (RouteLoopClock.IsDockUTInSpan false
            // forever -> a route that never delivers). Fail fast instead of
            // persisting a dead route.
            if (!IsDockUTWithinSpan(recordedDockUT, spanStartUT, undockUT))
            {
                ParsekLog.Info(Tag,
                    $"BuildRoute rejected: dock-ut-out-of-span source={source.RecordingId ?? "<none>"} " +
                    $"dockUT={recordedDockUT.ToString("R", ic)} spanStartUT={spanStartUT.ToString("R", ic)} " +
                    $"undockUT={undockUT.ToString("R", ic)} span={transitDuration.ToString("R", ic)}");
                return new RouteBuildOutcome { RejectReason = "dock-ut-out-of-span" };
            }

            double loopAnchorUT = initialStatus == RouteStatus.Active ? spanStartUT : -1.0;

            // (M-MIS-9-R1) Creation-time tree-membership snapshot scoping the
            // recovery-credit sum: every recording id in the source tree RIGHT
            // NOW, including the post-undock fly-home-and-recover leg (gotcha
            // G1). Post-creation branches mint new ids outside this set, so the
            // per-cycle credit cannot inflate. The defensive null-tree path
            // (production dialog/candidate sources always pass a committed
            // tree) leaves the snapshot EMPTY so the run-cost resolver fails
            // open to the whole current tree: a member-id fallback would
            // exclude the recover leg if the tree id resolved later (G1).
            var creationTreeRecordingIds = new HashSet<string>(StringComparer.Ordinal);
            if (committedTree?.Recordings != null)
            {
                foreach (string treeRecId in committedTree.Recordings.Keys)
                {
                    if (!string.IsNullOrEmpty(treeRecId))
                        creationTreeRecordingIds.Add(treeRecId);
                }
            }

            var route = new Route
            {
                Id = routeId,
                Name = routeName,
                Status = initialStatus,
                RecordingIds = recordingIds,
                SourceRefs = sourceRefs,
                Origin = origin,
                IsKscOrigin = isKscOrigin,
                IsHarvestOrigin = isHarvestOrigin,
                HarvestCaps = SelectRouteHarvestCaps(analysis, isHarvestOrigin, isPickupOrigin, isKscOrigin),
                Stops = stops,
                TransitDuration = transitDuration,
                DispatchInterval = dispatchInterval,
                CadenceMultiplier = cadenceMultiplier,
                // The span start: the root launch, or the origin undock on a
                // mid-tree docked-origin run (M-MIS-5 P2b).
                DispatchWindowEpochUT = spanStartUT,
                DispatchWindowPeriod = 0.0,
                // Placeholder until scheduler (Phase 6+) computes from epoch + interval.
                NextDispatchUT = spanStartUT + dispatchInterval,
                CostManifest = costManifest,
                InventoryCostManifest = inventoryCostManifest,
                PauseAfterCurrentCycle = false,
                CompletedCycles = 0,
                SkippedCycles = 0,
                LinkedRouteId = null,
                CurrentSegmentIndex = -1,
                PendingStopIndex = -1,
                // Backing-mission definition (design §0; Phase 5 capture).
                BackingMissionTreeId = source.TreeId,
                ExcludedIntervalKeys = excludedIntervalKeys,
                CreationTreeRecordingIds = creationTreeRecordingIds,
                RecordedDockUT = recordedDockUT,
                // A2 review fold: the route-span pair (RecordedDockUT /
                // DockMemberRecordingId) must reference the SAME leaf - the
                // run-end (last, max-DockUT) dock. RecordedDockUT already uses
                // lastAnalysisStop; key the member id on the last stop's source
                // too (falling back to the anchor `source` when the last stop
                // carries none). For a single-stop route lastAnalysisStop's
                // source IS `source`, so this is byte-identical; for a
                // cross-recording multi-stop route it keeps the pair coherent
                // (A4's end-trim resolves the dock window through
                // DockMemberRecordingId).
                DockMemberRecordingId = (lastAnalysisStop.SourceRecording ?? source).RecordingId,
                // (M-MIS-5 P2b) Persisted origin-undock span start; -1 on
                // launch-rooted routes (sparse in the codec). Anchors the
                // M-MIS-9 start-side freeze prong.
                RecordedOriginUndockUT = isMidTreeOrigin ? spanStartUT : -1.0,
                StartKind = isStopStart ? RouteStartKind.Stop
                    : isHarvestStart ? RouteStartKind.Harvest
                    : RouteStartKind.Default,
                SpanStartFloorUT = isHarvestStart ? spanStartUT : -1.0,
                StartWindowId = isStopStart ? analysis.StartWindowId : null,
                EndWindowId = string.IsNullOrEmpty(analysis.EndWindowId) ? null : analysis.EndWindowId,
                LoopAnchorUT = loopAnchorUT,
                LastObservedLoopCycleIndex = -1,
                // M5 (D3): a fresh route starts with the residual-modulo anchor
                // unset - the first owed crossing on a windowed route adopts it
                // and delivers. Explicit (matches the field default) so the
                // creation-default contract is visible at the build site.
                WindowAnchorCycleIndex = -1
            };

            LogBuiltRoute(routeId, originLabel, origin, source, spanStartUT, undockUT,
                recordedDockUT, transitDuration, dispatchInterval, cadenceMultiplier,
                recordingIds, excludedIntervalKeys, creationTreeRecordingIds, stops,
                isMultiStop, mode, ic);
            if (isStopStart)
            {
                ParsekLog.Info(Tag,
                    $"Built route loop start id={routeId} startKind=Stop " +
                    $"startWindow={analysis.StartWindowId ?? "<none>"} " +
                    $"spanStartUT={spanStartUT.ToString("R", ic)} " +
                    $"excludedKeys={excludedIntervalKeys.Count.ToString(ic)} " +
                    $"cost=[{FormatCostManifest(costManifest, ic)}] " +
                    $"costParts={inventoryCostManifest.Count.ToString(ic)}");
            }
            if (isHarvestStart)
            {
                ParsekLog.Info(Tag,
                    $"Built route loop start id={routeId} startKind=Harvest " +
                    $"window={analysis.FirstHarvestWindow.WindowId ?? "<none>"} " +
                    $"body={analysis.FirstHarvestWindow.BodyName ?? "<none>"} " +
                    $"spanStartUT={spanStartUT.ToString("R", ic)} " +
                    $"excludedKeys={excludedIntervalKeys.Count.ToString(ic)} " +
                    $"caps={(route.HarvestCaps?.Count ?? 0).ToString(ic)}");
            }
            if (!string.IsNullOrEmpty(route.EndWindowId))
            {
                ParsekLog.Info(Tag,
                    $"Built route loop end id={routeId} endWindow={route.EndWindowId} " +
                    $"spanEndUT={recordedDockUT.ToString("R", ic)} " +
                    $"stops={stops.Count.ToString(ic)}");
            }
            // Measured only (plan-route-instant-docks.md): the docked stays inside the run and
            // what would be left out of them, two lines; nothing reads them.
            LogDockedStays(route, analysis, committedTree, spanStartUT, recordedDockUT);

            return new RouteBuildOutcome { Route = route };
        }

        /// <summary>
        /// The docked stays inside the run [<paramref name="spanStartUT"/>,
        /// <paramref name="spanEndUT"/>] of a route built from <paramref name="analysis"/> on
        /// <paramref name="tree"/> (<see cref="RouteDockedStays.Read"/> over the analysis' stops
        /// and source path). Empty for a refused analysis. Pure.
        /// </summary>
        internal static List<RouteDockedStay> ReadDockedStays(
            RouteAnalysisResult analysis, RecordingTree tree, double spanStartUT, double spanEndUT,
            Func<string, double> bodyGravParameter, Func<string, double> bodyRotationPeriod)
        {
            if (analysis == null || !analysis.IsEligible)
                return new List<RouteDockedStay>();
            return RouteDockedStays.Read(
                ResolveAnalysisStops(analysis),
                tree?.Recordings,
                tree != null ? RouteAnalysisEngine.CollectSourcePathRecordingIds(tree) : null,
                spanStartUT, spanEndUT, bodyGravParameter, bodyRotationPeriod);
        }

        /// <summary>
        /// The build's <c>Docked stays:</c> and <c>Docked stay cuts:</c> Info lines
        /// (plan-route-instant-docks.md): the stays as the analysis holds them, then the plan
        /// made from the finished route, the way a stored route reads it (without the station
        /// legs the backing mission also leaves out, which can only keep more). Skipped while
        /// logging is suppressed: the Trim window's Quiet scratch builds and dry probes run
        /// inside <see cref="ParsekLog.SuppressScope"/>, so only a real build (create, Trim
        /// Apply) reads and writes. Body data from the live bodies. Never throws: a reader
        /// fault is one Warn and the build is unchanged.
        /// </summary>
        private static void LogDockedStays(
            Route route, RouteAnalysisResult analysis, RecordingTree tree, double spanStartUT, double spanEndUT)
        {
            if (ParsekLog.SuppressLogging)
                return;
            string routeId = route.Id;
            try
            {
                IBodyInfo bodies = FlightGlobalsBodyInfo.Instance;
                List<RouteDockedStay> stays = ReadDockedStays(analysis, tree, spanStartUT, spanEndUT,
                    bodies.GravParameter, bodies.RotationPeriod);
                ParsekLog.Info(Tag, RouteDockedStays.FormatLogLine(routeId, spanStartUT, spanEndUT, stays));
                List<RouteDockedStay> stored = RouteBackingMission.ReadDockedStays(route, tree,
                    route.ExcludedIntervalKeys, bodies.GravParameter, bodies.RotationPeriod,
                    out double loopStartUT, out double loopEndUT);
                ParsekLog.Info(Tag, RouteStayCuts.FormatLogLine(routeId, loopStartUT, loopEndUT,
                    RouteStayCuts.Plan(stored, loopStartUT, loopEndUT)));
            }
            catch (Exception ex)
            {
                ParsekLog.Warn(Tag, $"Docked stays: id={routeId ?? "<none>"} reader failed: " +
                    $"{ex.GetType().Name}: {ex.Message}");
            }
        }

        /// <summary>
        /// The <c>start-trim-unresolved</c> refusal: a Stop or mining start whose start
        /// trim cannot vouch for its excluded set (<paramref name="cause"/>:
        /// <c>no-carrier</c>, <c>ambiguous-undock-before-start</c>,
        /// <c>ambiguous-undock-in-span</c>). The span checks cannot catch every such set
        /// (a depot leg that ends inside the span moves neither end; the mining check is
        /// one-sided on the start), so the build refuses instead of drawing a depot over
        /// the live one.
        /// </summary>
        private static RouteBuildOutcome RejectStartTrimUnresolved(
            Recording source, RecordingTree tree, string startKind, string cause, int excludedKeys)
        {
            var ic = CultureInfo.InvariantCulture;
            ParsekLog.Info(Tag,
                $"BuildRoute rejected: start-trim-unresolved source={source?.RecordingId ?? "<none>"} " +
                $"tree={tree?.Id ?? "<none>"} start={startKind} cause={cause} " +
                $"excludedKeys={excludedKeys.ToString(ic)}");
            return new RouteBuildOutcome { RejectReason = "start-trim-unresolved" };
        }

        /// <summary>
        /// Origin discovery (phase extract of <see cref="BuildRoute"/>). KSC-origin
        /// if recording carries a launch site name AND was launched from Kerbin.
        /// Otherwise non-KSC origin requires
        /// <c>RouteOriginProof.StartDockedOriginVesselPid != 0</c>. The M2 harvest
        /// origin admits an originless run whose delivered resources were all
        /// witnessed-harvested; the M3 pickup origin (out param
        /// <paramref name="isPickupOrigin"/>) admits an originless PURE-PICKUP run
        /// that loaded cargo FROM the dock endpoint with NOTHING delivered. Endpoint
        /// coords default to zero for the launch-site path — the scheduler resolves
        /// real coords from the launch-site name. The non-KSC path uses the proof's
        /// origin endpoint descriptor (M1) when present; pre-descriptor proofs keep
        /// the PID-only shape. Returns the <c>endpoint-missing</c>
        /// <see cref="RouteBuildOutcome"/> when no origin resolves, otherwise
        /// <c>null</c> with the origin written through the <c>out</c> params.
        /// </summary>
        private static RouteBuildOutcome TryResolveRouteOrigin(
            RouteAnalysisResult analysis,
            Recording source,
            Recording originRec,
            bool isTrimmedStart,
            out RouteEndpoint origin,
            out string originLabel,
            out bool isKscOrigin,
            out bool isHarvestOrigin,
            out bool isPickupOrigin)
        {
            // A trimmed start's origin is its start, whatever the tree root
            // proves: a stop start's is its start window's depot (plan 2.2, the
            // mid-tree branch), a mining-site start's the mining site (plan 2.4,
            // the harvest branch), so both skip the KSC and start-docked branches.
            isKscOrigin =
                !isTrimmedStart
                && !string.IsNullOrEmpty(originRec.LaunchSiteName)
                && HomeWorld.IsHomeBodyName(originRec.StartBodyName);

            // M3 pickup direction (plan D8): an originless PURE-PICKUP run loads
            // its cargo FROM the dock endpoint (the reverse of delivery), so it
            // has no KSC launch, no start-docked origin proof, and no harvest
            // origin - the v0 chain below would reject it endpoint-missing. The
            // endpoint IS the source (debited later, Phase 3/4), so admit it: a
            // populated load manifest with NO delivery is the witnessed proof
            // the cargo came aboard. Resolution metadata only - a window that
            // ALSO delivers (mixed) keeps its real KSC / docked origin and never
            // reaches this branch.
            bool hasResourceLoad = analysis.ResourceLoadManifest != null
                && analysis.ResourceLoadManifest.Count > 0;
            bool hasInventoryLoad = analysis.InventoryLoadManifest != null
                && analysis.InventoryLoadManifest.Count > 0;
            bool hasLoad = hasResourceLoad || hasInventoryLoad;
            bool hasDelivery =
                (analysis.ResourceDeliveryManifest != null
                    && analysis.ResourceDeliveryManifest.Count > 0)
                || (analysis.InventoryDeliveryManifest != null
                    && analysis.InventoryDeliveryManifest.Count > 0);

            isHarvestOrigin = false;
            isPickupOrigin = false;
            if (isKscOrigin)
            {
                origin = new RouteEndpoint
                {
                    VesselPersistentId = 0,
                    // The home world's name (the guard above proved StartBodyName is it).
                    BodyName = originRec.StartBodyName,
                    // v0: launch-site coordinates resolved at dispatch time by name.
                    // TODO: item 5 scheduler must resolve KSC coords via source ref → recording →
                    // LaunchSiteName, going through EffectiveState.ComputeERS(). The Route does NOT
                    // persist LaunchSiteName - only Origin.BodyName (the home world) and IsKscOrigin == true.
                    Latitude = 0.0,
                    Longitude = 0.0,
                    Altitude = 0.0,
                    IsSurface = true
                };
                originLabel = "ksc";
            }
            else if (!isTrimmedStart && RouteAnalysisEngine.HasDockedOriginProof(originRec))
            {
                RouteOriginProof originProof = originRec.RouteOriginProof;
                if (!string.IsNullOrEmpty(originProof.StartDockedOriginBodyName))
                {
                    // M1: the proof carries the origin endpoint descriptor captured at
                    // recording start, so build a real-coordinate endpoint. Surface-base
                    // origins thereby reach RouteEndpointResolver's proximity fallback when
                    // the depot cannot be resolved by identity.
                    //
                    // THE PID IS NO LONGER ALWAYS 0 (P12 corrects the claim this comment
                    // used to make). It is 0 at CAPTURE, and the UNDOCK bind stamps the
                    // origin half's live pid whenever the launch-guid gate clears it
                    // (RouteProofCapture.DecideOriginPidStamp). A bound proof therefore
                    // usually carries a real pid, and one that reads 0 means either no live
                    // vessel resolved for that half or the stamp was REFUSED as a
                    // self-origin. Either way the IDENTITY is RootPartUId and
                    // RouteEndpointResolver tries the ROOT-PART step first; the pid is a
                    // corroborating fallback behind it, not the resolution path.
                    origin = new RouteEndpoint
                    {
                        VesselPersistentId = originProof.StartDockedOriginVesselPid,
                        // The launch guid the bind read WHEN it stamped that pid, so the
                        // resolver's PID step can be guid-gated instead of accepting a
                        // craft-baked match from a different launch of the same .craft
                        // (RESOLVER-PID-STEP-NOT-GUID-GATED). Null on every proof bound
                        // before the key existed and on every evidence-free stamp, which
                        // leaves those routes on the ungated behaviour they always had.
                        LaunchGuid = originProof.StartDockedOriginVesselGuid,
                        RootPartUId = originProof.StartDockedOriginRootPartUId,
                        BodyName = originProof.StartDockedOriginBodyName,
                        Latitude = originProof.StartDockedOriginLatitude,
                        Longitude = originProof.StartDockedOriginLongitude,
                        Altitude = originProof.StartDockedOriginAltitude,
                        IsSurface = originProof.StartDockedOriginIsSurface
                    };
                }
                else
                {
                    // Pre-descriptor proof (recorded before M1): depot vessel coords
                    // were not captured, so keep the PID-only endpoint shape; the
                    // scheduler resolves the live vessel by pid at dispatch time.
                    origin = new RouteEndpoint
                    {
                        VesselPersistentId = originProof.StartDockedOriginVesselPid,
                        // Same guid, same reason: this branch resolves by pid at dispatch
                        // time and is exactly where an ungated pid does the most damage.
                        LaunchGuid = originProof.StartDockedOriginVesselGuid,
                        RootPartUId = originProof.StartDockedOriginRootPartUId,
                        BodyName = originRec.StartBodyName ?? string.Empty,
                        Latitude = 0.0,
                        Longitude = 0.0,
                        Altitude = 0.0,
                        IsSurface = false
                    };
                }
                originLabel =
                    "non-ksc:pid=" + origin.VesselPersistentId.ToString(CultureInfo.InvariantCulture)
                    + ":root=" + originProof.StartDockedOriginRootPartUId.ToString(CultureInfo.InvariantCulture);
            }
            else if (analysis.IsMidTreeDockedOrigin
                && analysis.OriginConnectionWindow != null
                && analysis.OriginConnectionWindow.EndpointAtDock.HasValue)
            {
                // (M-MIS-5 P2b) Mid-tree docked origin: the tree root proves
                // neither KSC nor start-docked, but the run begins at a recorded
                // docked-origin window - the depot endpoint captured at that
                // window's dock IS the origin (same real-coordinate quality as
                // the M1 descriptor path; its pid resolves the live depot at
                // dispatch time and the origin debit follows the M1 docked-origin
                // contract).
                RouteEndpoint originWindowEndpoint =
                    analysis.OriginConnectionWindow.EndpointAtDock.Value;
                origin = new RouteEndpoint
                {
                    VesselPersistentId = originWindowEndpoint.VesselPersistentId,
                    // CARRY THE IDENTITY FIELDS, not just the pid. This branch used to copy
                    // the window endpoint field by field and silently drop both launch-unique
                    // keys, so a mid-tree docked origin resolved pid -> proximity with the
                    // root-part step unreachable - the same construction that made a docked
                    // destination transferable to its visitor
                    // (ROUTE-ENDPOINT-TRANSFER-DOCKED-DOMINANT-PARTNER). Zero / null on a
                    // window captured before those keys existed, which is the old behaviour.
                    RootPartUId = originWindowEndpoint.RootPartUId,
                    LaunchGuid = originWindowEndpoint.LaunchGuid,
                    BodyName = originWindowEndpoint.BodyName ?? string.Empty,
                    Latitude = originWindowEndpoint.Latitude,
                    Longitude = originWindowEndpoint.Longitude,
                    Altitude = originWindowEndpoint.Altitude,
                    IsSurface = originWindowEndpoint.IsSurface
                };
                originLabel =
                    (isTrimmedStart ? "stop:pid=" : "midtree:pid=")
                    + origin.VesselPersistentId.ToString(CultureInfo.InvariantCulture);
            }
            else if (analysis.IsHarvestOrigin && analysis.FirstHarvestWindow != null)
            {
                // M2 harvest origin (plan D7): the run started undocked but
                // every delivered resource was covered by witnessed harvest,
                // so the "origin" is the environment. Build a DISPLAY-ONLY
                // endpoint from the FIRST harvest window's open location
                // (pid 0 - there is no origin vessel to resolve; dispatch
                // eligibility skips origin resolution and the cargo gate).
                RouteHarvestWindow firstWindow = analysis.FirstHarvestWindow;
                origin = new RouteEndpoint
                {
                    VesselPersistentId = 0,
                    BodyName = firstWindow.BodyName ?? string.Empty,
                    Latitude = firstWindow.Latitude,
                    Longitude = firstWindow.Longitude,
                    Altitude = firstWindow.Altitude,
                    IsSurface = IsSurfaceSituation(firstWindow.SituationAtOpen)
                };
                isHarvestOrigin = true;
                originLabel = "harvest";
            }
            else if (hasLoad && !hasDelivery
                && analysis.ConnectionWindow.EndpointAtDock.HasValue)
            {
                // M3 pickup origin (plan D8): the run loaded cargo FROM the dock
                // endpoint with NOTHING delivered (pure pickup, resource AND/OR
                // inventory). The endpoint IS the source - debited at the
                // per-window pickup applier (Phase 3/4 resources, Phase 5
                // inventory), NOT at dispatch and NOT against funds - so the
                // origin is a DISPLAY-ONLY descriptor built from the connection
                // window's pickup endpoint (its pid resolves the live source
                // vessel at debit time; cost manifests stay EMPTY below,
                // mirroring the harvest-origin no-debit shape). A MIXED window
                // (loads AND delivers) keeps its real KSC / docked origin and
                // never lands here (the hasDelivery guard).
                RouteEndpoint pickupEndpoint = analysis.ConnectionWindow.EndpointAtDock.Value;
                origin = new RouteEndpoint
                {
                    VesselPersistentId = pickupEndpoint.VesselPersistentId,
                    // Same carry, same reason: a pickup origin resolves the live SOURCE vessel
                    // at debit time, so dropping its identity keys left it on pid + proximity.
                    RootPartUId = pickupEndpoint.RootPartUId,
                    LaunchGuid = pickupEndpoint.LaunchGuid,
                    BodyName = pickupEndpoint.BodyName ?? string.Empty,
                    Latitude = pickupEndpoint.Latitude,
                    Longitude = pickupEndpoint.Longitude,
                    Altitude = pickupEndpoint.Altitude,
                    IsSurface = pickupEndpoint.IsSurface
                };
                isPickupOrigin = true;
                originLabel =
                    "pickup:pid=" + origin.VesselPersistentId.ToString(CultureInfo.InvariantCulture);
            }
            else
            {
                origin = default;
                originLabel = null;
                ParsekLog.Info(Tag,
                    $"BuildRoute rejected: endpoint-missing (origin unresolvable) source={source.RecordingId ?? "<none>"} " +
                    $"originRec={originRec.RecordingId ?? "<none>"} " +
                    $"launchSite={(string.IsNullOrEmpty(originRec.LaunchSiteName) ? "<none>" : originRec.LaunchSiteName)} " +
                    $"startBody={originRec.StartBodyName ?? "<none>"} originProof={(originRec.RouteOriginProof != null ? "yes" : "no")} " +
                    $"harvestOrigin={(analysis.IsHarvestOrigin ? "yes-but-no-window" : "no")} " +
                    $"resourceLoad={(hasResourceLoad ? "yes" : "no")} " +
                    $"inventoryLoad={(hasInventoryLoad ? "yes" : "no")} delivery={(hasDelivery ? "yes" : "no")} " +
                    $"pickupEndpoint={(analysis.ConnectionWindow.EndpointAtDock.HasValue ? "yes" : "no")}");
                return new RouteBuildOutcome { RejectReason = "endpoint-missing" };
            }

            return null;
        }

        /// <summary>
        /// Source-ref derivation (phase extract of <see cref="BuildRoute"/>).
        /// (must-fix #3) Widen the source set to EVERY [root..dock] member recording
        /// so RevalidateSources tracks the whole rendered path, not just the leaf,
        /// then build one <see cref="RouteSourceRef"/> per member ordered
        /// deterministically by TreeOrder then recording id. Writes the parallel
        /// <paramref name="sourceRefs"/> / <paramref name="recordingIds"/> lists.
        /// </summary>
        private static void BuildRouteSourceRefs(
            RecordingTree committedTree,
            Recording source,
            double recordedDockUT,
            double rootLaunchUT,
            Recording originCarrier,
            out List<RouteSourceRef> sourceRefs,
            out List<string> recordingIds)
        {
            // (must-fix #3) Widen the source set to EVERY [root..dock] member
            // recording so RevalidateSources tracks the whole rendered path, not
            // just the leaf. The member set is the KEPT-intervals' recording ids
            // from the same composition walk RouteBackingMission uses. The leaf
            // (dock child) always stays in the set (it carries the delivery
            // binding) even though it is NOT rendered; fall back to the leaf alone
            // when the walk yields nothing.
            HashSet<string> memberRecordingIds = committedTree != null
                ? RouteBackingMission.ComputeMemberRecordingIds(committedTree, recordedDockUT, rootLaunchUT)
                : new HashSet<string>();
            // The leaf (dock child) is ALWAYS a member: it carries the delivery
            // binding even when the composition walk surfaced the transport via its
            // root through-line head instead of the leaf id.
            if (!string.IsNullOrEmpty(source.RecordingId))
                memberRecordingIds.Add(source.RecordingId);

            // One RouteSourceRef per member recording. Resolve each id to its
            // recording (the leaf falls back to the analysis source), order
            // deterministically by TreeOrder then recording id so save round-trips
            // are stable, and compute each member's proof hash from its own
            // recording.
            sourceRefs = new List<RouteSourceRef>();
            recordingIds = new List<string>();
            var memberRecs = new List<Recording>();
            var seenMembers = new HashSet<string>(StringComparer.Ordinal);
            foreach (string mid in memberRecordingIds)
            {
                Recording memberRec = null;
                if (committedTree?.Recordings != null)
                    committedTree.Recordings.TryGetValue(mid, out memberRec);
                if (memberRec == null && string.Equals(mid, source.RecordingId, StringComparison.Ordinal))
                    memberRec = source;
                if (memberRec != null && !string.IsNullOrEmpty(memberRec.RecordingId)
                    && seenMembers.Add(memberRec.RecordingId))
                    memberRecs.Add(memberRec);
            }
            // Safety net: the leaf source must always carry a ref even if it was
            // absent from both the member set and the tree (e.g. null tree path).
            if (!string.IsNullOrEmpty(source.RecordingId) && seenMembers.Add(source.RecordingId))
                memberRecs.Add(source);
            // (M-MIS-5 P2b) The origin window's carrier recording (the
            // dock-merged child at the origin depot) joins the refs exactly like
            // the delivery leaf: it holds the origin binding and must be
            // revalidation-tracked even though the docked origin stretch is not
            // rendered. Null on every launch-rooted route.
            if (originCarrier != null && !string.IsNullOrEmpty(originCarrier.RecordingId)
                && seenMembers.Add(originCarrier.RecordingId))
                memberRecs.Add(originCarrier);
            memberRecs.Sort((a, b) =>
            {
                int byOrder = a.TreeOrder.CompareTo(b.TreeOrder);
                return byOrder != 0
                    ? byOrder
                    : string.Compare(a.RecordingId, b.RecordingId, StringComparison.Ordinal);
            });
            for (int i = 0; i < memberRecs.Count; i++)
            {
                Recording memberRec = memberRecs[i];
                sourceRefs.Add(new RouteSourceRef
                {
                    RecordingId = memberRec.RecordingId,
                    TreeId = memberRec.TreeId,
                    TreeOrder = memberRec.TreeOrder,
                    RecordingFormatVersion = memberRec.RecordingFormatVersion,
                    RecordingSchemaGeneration = memberRec.RecordingSchemaGeneration,
                    SidecarEpoch = RouteSourceRef.EffectiveSidecarEpoch(
                        memberRec.SidecarEpoch, memberRec.SidecarEpochAdvancePending),
                    StartUT = memberRec.StartUT,
                    EndUT = memberRec.EndUT,
                    RouteProofHash = RouteProofHasher.ComputeRouteProofHashFromRecording(memberRec)
                });
                recordingIds.Add(memberRec.RecordingId);
            }
        }

        /// <summary>
        /// Cost-manifest derivation (phase extract of <see cref="BuildRoute"/>).
        /// CostManifest / InventoryCostManifest mirror what each cycle delivers —
        /// items debit what they deliver in v0. Future cost shaping can diverge from
        /// delivery. M2 adjustments (delivery manifests stay untouched in both):
        /// HARVEST origin (plan D7) -> empty cost manifests; PICKUP origin (plan
        /// D6/D8) -> empty cost manifests too (a pure-pickup run delivers nothing,
        /// so its dispatch-time cost is empty, mirroring the harvest no-debit shape;
        /// the loaded cargo debits its physical SOURCE at the per-window pickup
        /// applier, never funds and never the dispatch-time origin cost); DOCKED
        /// origin with harvest data (plan D8) -> reduce each delivered resource's
        /// debit basis by its witnessed harvested amount, removing entries that
        /// reduce to zero; a DOCKED origin with two or more stops instead pays the
        /// analysis' Default depot draw over every stop (the stop-start clamp,
        /// ROUTE-DEPOT-DEBIT-FIRST-STOP-ONLY). Writes the <paramref name="costManifest"/> /
        /// <paramref name="inventoryCostManifest"/> out params.
        /// </summary>
        private static void BuildRouteCostManifests(
            RouteAnalysisResult analysis,
            bool isHarvestOrigin,
            bool isPickupOrigin,
            bool isKscOrigin,
            bool isStopStart,
            CultureInfo ic,
            out Dictionary<string, double> costManifest,
            out List<InventoryPayloadItem> inventoryCostManifest)
        {
            if (isStopStart)
            {
                // Stop start (plan 2.3): the start depot pays what the provenance
                // clamp draws from its witnessed load, never more; transit fuel
                // stays free (the docked-origin contract).
                costManifest = analysis.OriginDrawManifest != null
                    ? new Dictionary<string, double>(analysis.OriginDrawManifest)
                    : new Dictionary<string, double>();
                inventoryCostManifest = analysis.OriginDrawInventory != null
                    ? RouteProofMetadata.CloneInventoryPayloadItems(analysis.OriginDrawInventory)
                    : new List<InventoryPayloadItem>();
                return;
            }
            if (isHarvestOrigin || isPickupOrigin)
            {
                costManifest = new Dictionary<string, double>();
                inventoryCostManifest = new List<InventoryPayloadItem>();
            }
            else if (!isKscOrigin && analysis.DefaultDepotDrawManifest != null)
            {
                // A docked depot origin with two or more stops pays for what
                // every stop receives from it, by the same clamp the stop start
                // uses (ROUTE-DEPOT-DEBIT-FIRST-STOP-ONLY). Harvest is already
                // out of its pool, so the D8 reduction below does not run.
                costManifest = new Dictionary<string, double>(analysis.DefaultDepotDrawManifest);
                inventoryCostManifest = analysis.DefaultDepotDrawInventory != null
                    ? RouteProofMetadata.CloneInventoryPayloadItems(analysis.DefaultDepotDrawInventory)
                    : new List<InventoryPayloadItem>();
                ParsekLog.Info(Tag,
                    $"Default depot draw: stops={(analysis.Stops?.Count ?? 0).ToString(ic)} " +
                    $"draw=[{FormatCostManifest(costManifest, ic)}] " +
                    $"drawParts={inventoryCostManifest.Count.ToString(ic)} " +
                    $"firstStopDelivery=[{FormatCostManifest(analysis.ResourceDeliveryManifest, ic)}]");
            }
            else
            {
                costManifest = analysis.ResourceDeliveryManifest != null
                    ? new Dictionary<string, double>(analysis.ResourceDeliveryManifest)
                    : new Dictionary<string, double>();
                inventoryCostManifest = analysis.InventoryDeliveryManifest != null
                    ? new List<InventoryPayloadItem>(analysis.InventoryDeliveryManifest)
                    : new List<InventoryPayloadItem>();

                // The converters' input (an ISRU refinery's Ore that became the
                // delivered LiquidFuel) is the docked origin's to pay, like the
                // delivery itself (owner ruling 2026-12-19, "Charge the converted
                // input"): added BEFORE the D8 reduction, so ore the run mined
                // itself pays for it first. A KSC origin is free.
                if (!isKscOrigin)
                    ChargeConvertedInput(costManifest, analysis.ConvertedInputManifest, ic);

                // D8: non-KSC docked origin only - KSC CostManifest semantics
                // stay unchanged.
                // The reduction credits the PLAUSIBLE harvest
                // (HARVEST-ROUTE-PLAUSIBILITY-CAP): a catch-up burst in the
                // recorded run must not come off the origin debit every cycle.
                if (!isKscOrigin && analysis.HarvestedManifest != null
                    && analysis.HarvestedManifest.Count > 0)
                {
                    ReduceCostManifestByHarvested(
                        costManifest,
                        analysis.PlausibleHarvestedManifest ?? analysis.HarvestedManifest,
                        ic);
                }
            }
        }

        /// <summary>
        /// True when <paramref name="trim"/> asks for the start and end
        /// <paramref name="analysis"/> was made for (a choice with no end also
        /// matches an end the analysis derived, <see cref="RouteAnalysisResult.EndWindowDerived"/>).
        /// </summary>
        internal static bool TrimChoiceMatchesAnalysis(RouteTrimChoice trim, RouteAnalysisResult analysis)
        {
            RouteStartKind asked = RouteTrimChoice.StartKindOf(trim);
            if (asked != analysis.StartKind)
                return false;
            string askedEnd = string.IsNullOrEmpty(trim?.EndWindowId) ? null : trim.EndWindowId;
            string analysisEnd = string.IsNullOrEmpty(analysis.EndWindowId) ? null : analysis.EndWindowId;
            // A choice with no end matches the end the analysis derived when the
            // clamp dropped the flight's last stops.
            bool derivedForNoEnd = askedEnd == null && analysis.EndWindowDerived;
            if (!derivedForNoEnd && !string.Equals(askedEnd, analysisEnd, StringComparison.Ordinal))
                return false;
            return asked != RouteStartKind.Stop
                || string.Equals(trim.Start.WindowId, analysis.StartWindowId, StringComparison.Ordinal);
        }

        private static string FormatCostManifest(Dictionary<string, double> manifest, CultureInfo ic)
        {
            if (manifest == null || manifest.Count == 0)
                return string.Empty;
            var names = new List<string>(manifest.Keys);
            names.Sort(StringComparer.Ordinal);
            var parts = new List<string>(names.Count);
            for (int i = 0; i < names.Count; i++)
                parts.Add(names[i] + ":" + manifest[names[i]].ToString("R", ic));
            return string.Join(",", parts);
        }

        /// <summary>
        /// The plausibility caps the built route reports
        /// (HARVEST-ROUTE-PLAUSIBILITY-CAP). A harvest-origin route reports the
        /// delivery caps the analysis applied. A docked-origin route whose debit the
        /// D8 reduction lowered reports each capped resource whose cap changed that
        /// reduction (the credit is min(delivered, harvest), so a cap above the
        /// delivery changes nothing), with Recorded / Cap as the credit before and
        /// after. Every other route reports null: harvest credits nothing there.
        /// </summary>
        internal static List<HarvestCapEntry> SelectRouteHarvestCaps(
            RouteAnalysisResult analysis,
            bool isHarvestOrigin,
            bool isPickupOrigin,
            bool isKscOrigin)
        {
            if (analysis?.HarvestCaps == null || analysis.HarvestCaps.Count == 0)
                return null;
            if (isHarvestOrigin)
                return new List<HarvestCapEntry>(analysis.HarvestCaps);
            if (isPickupOrigin || isKscOrigin || analysis.ResourceDeliveryManifest == null)
                return null;

            var caps = new List<HarvestCapEntry>();
            for (int i = 0; i < analysis.HarvestCaps.Count; i++)
            {
                HarvestCapEntry cap = analysis.HarvestCaps[i];
                if (cap.Resource == null
                    || !analysis.ResourceDeliveryManifest.TryGetValue(cap.Resource, out double delivered)
                    || delivered <= 0.0)
                    continue;
                double before = Math.Min(delivered, cap.Recorded);
                double after = Math.Min(delivered, cap.Cap);
                if (before - after > RouteHarvestAnalysis.GainEpsilon)
                    caps.Add(new HarvestCapEntry { Resource = cap.Resource, Recorded = before, Cap = after });
            }
            return caps.Count > 0 ? caps : null;
        }

        /// <summary>
        /// Built-route summary log (phase extract of <see cref="BuildRoute"/>); the
        /// final summary <see cref="ParsekLog.Info"/> (anchor-stop headline)
        /// verbatim, plus the M4a multi-stop per-stop summary line (emitted only for
        /// a multi-stop route, so the single-stop common case logs unchanged).
        /// </summary>
        private static void LogBuiltRoute(
            string routeId,
            string originLabel,
            RouteEndpoint origin,
            Recording source,
            double spanStartUT,
            double undockUT,
            double recordedDockUT,
            double transitDuration,
            double dispatchInterval,
            int cadenceMultiplier,
            List<string> recordingIds,
            HashSet<string> excludedIntervalKeys,
            HashSet<string> creationTreeRecordingIds,
            List<RouteStop> stops,
            bool isMultiStop,
            Game.Modes mode,
            CultureInfo ic)
        {
            string shortId = !string.IsNullOrEmpty(routeId) && routeId.Length > 8
                ? routeId.Substring(0, 8)
                : routeId ?? "<no-id>";
            // The stop-* counts report the ANCHOR (first/min-DockUT) stop, the same
            // tokens the single-stop build logged (byte-identical anchor; the
            // multi-stop per-stop breakdown is the separate summary line below).
            RouteStop anchorStop = stops[0];
            int stopResources = anchorStop.DeliveryManifest != null ? anchorStop.DeliveryManifest.Count : 0;
            int stopInventory = anchorStop.InventoryDeliveryManifest != null
                ? anchorStop.InventoryDeliveryManifest.Count
                : 0;
            // M3: per-stop pickup-direction count (resource load manifest size).
            int stopPickup = anchorStop.PickupManifest != null ? anchorStop.PickupManifest.Count : 0;
            int stopInventoryPickup = anchorStop.InventoryPickupManifest != null
                ? anchorStop.InventoryPickupManifest.Count
                : 0;
            ParsekLog.Info(Tag,
                $"Built route id={shortId} origin={originLabel} " +
                $"originSurface={(origin.IsSurface ? "1" : "0")} " +
                $"originLat={origin.Latitude.ToString("R", ic)} " +
                $"originLon={origin.Longitude.ToString("R", ic)} " +
                $"originAlt={origin.Altitude.ToString("R", ic)} " +
                $"tree={source.TreeId ?? "<none>"} " +
                $"spanStartUT={spanStartUT.ToString("R", ic)} " +
                $"undockUT={undockUT.ToString("R", ic)} " +
                $"dockUT={recordedDockUT.ToString("R", ic)} " +
                $"span={transitDuration.ToString("R", ic)} " +
                $"interval={dispatchInterval.ToString("R", ic)} " +
                $"cadenceN={cadenceMultiplier.ToString(ic)} " +
                $"members={recordingIds.Count.ToString(ic)} " +
                $"excluded={excludedIntervalKeys.Count.ToString(ic)} " +
                $"creationTreeRecordings={creationTreeRecordingIds.Count.ToString(ic)} " +
                $"stops={stops.Count.ToString(ic)} " +
                $"stop-resources={stopResources.ToString(ic)} " +
                $"stop-inventory={stopInventory.ToString(ic)} " +
                $"stop-pickup={stopPickup.ToString(ic)} " +
                $"stop-inventory-pickup={stopInventoryPickup.ToString(ic)} " +
                $"mode={mode}");

            // M4a (plan D4): one-line per-stop summary for a multi-stop route
            // (stop count + each stop's dock UT + endpoint pid/body). Single-stop
            // routes skip this (the headline line already carries the anchor's
            // stop-* counts) so the common-case log stays unchanged.
            if (isMultiStop)
            {
                var stopDetails = new List<string>(stops.Count);
                for (int i = 0; i < stops.Count; i++)
                {
                    RouteStop s = stops[i];
                    stopDetails.Add(
                        $"#{i.ToString(ic)}:dockUT={s.RecordedDockUT.ToString("R", ic)}" +
                        $",seg={s.SegmentIndexBefore.ToString(ic)}" +
                        $",offset={s.DeliveryOffsetSeconds.ToString("R", ic)}" +
                        $",pid={s.Endpoint.VesselPersistentId.ToString(ic)}" +
                        $",body={(string.IsNullOrEmpty(s.Endpoint.BodyName) ? "<none>" : s.Endpoint.BodyName)}" +
                        $",deliver={(s.DeliveryManifest != null ? s.DeliveryManifest.Count : 0).ToString(ic)}" +
                        $",pickup={(s.PickupManifest != null ? s.PickupManifest.Count : 0).ToString(ic)}");
                }
                ParsekLog.Info(Tag,
                    $"Built multi-stop route id={shortId} stops={stops.Count.ToString(ic)} " +
                    "[" + string.Join(" ", stopDetails) + "]");
            }
        }

        /// <summary>
        /// D8 debit-basis reduction (M2): per delivered resource,
        /// <c>cost[r] = max(0, delivery[r] - harvested[r])</c>; entries that
        /// reduce to zero are REMOVED from the manifest, not kept as zero
        /// (review finding 16: matches the sparse-codec conventions and keeps
        /// the OriginHasCargo short-resource naming clean). "Zero" uses
        /// <see cref="RouteHarvestAnalysis.GainEpsilon"/> - a fully-harvested
        /// delivery whose subtraction leaves double-rounding residue (1e-13
        /// scale) must remove the entry, not keep a float-residue debit that
        /// would still gate OriginHasCargo on a resource the depot never owes.
        /// Mutates <paramref name="costManifest"/> in place and logs the
        /// reduction.
        /// </summary>
        /// <summary>
        /// Adds the converters' input (<see cref="RouteAnalysisResult.ConvertedInputManifest"/>)
        /// to <paramref name="costManifest"/>, in place, and logs one
        /// <c>costManifestChargedConvertedInput=[...]</c> line when anything was added.
        /// Pure apart from the log.
        /// </summary>
        internal static void ChargeConvertedInput(
            Dictionary<string, double> costManifest,
            Dictionary<string, double> convertedInput,
            CultureInfo ic)
        {
            if (costManifest == null || convertedInput == null || convertedInput.Count == 0)
                return;
            var names = new List<string>(convertedInput.Keys);
            names.Sort(StringComparer.Ordinal);
            var charged = new List<string>();
            for (int i = 0; i < names.Count; i++)
            {
                double amount = convertedInput[names[i]];
                if (!(amount > RouteHarvestAnalysis.GainEpsilon))
                    continue;
                costManifest.TryGetValue(names[i], out double have);
                costManifest[names[i]] = have + amount;
                charged.Add(names[i] + ":" + amount.ToString("R", ic));
            }
            if (charged.Count > 0)
                ParsekLog.Info(Tag,
                    "BuildRoute: costManifestChargedConvertedInput=[" + string.Join(",", charged) + "]");
        }

        internal static void ReduceCostManifestByHarvested(
            Dictionary<string, double> costManifest,
            Dictionary<string, double> harvestedManifest,
            CultureInfo ic)
        {
            if (costManifest == null || costManifest.Count == 0
                || harvestedManifest == null || harvestedManifest.Count == 0)
                return;

            var reductions = new List<string>();
            var names = new List<string>(costManifest.Keys);
            for (int i = 0; i < names.Count; i++)
            {
                string name = names[i];
                if (!harvestedManifest.TryGetValue(name, out double harvested)
                    || harvested <= 0.0)
                    continue;

                double before = costManifest[name];
                double after = before - harvested;
                if (after > RouteHarvestAnalysis.GainEpsilon)
                {
                    costManifest[name] = after;
                    reductions.Add(
                        $"{name}:{before.ToString("R", ic)}->{after.ToString("R", ic)}");
                }
                else
                {
                    costManifest.Remove(name);
                    reductions.Add($"{name}:{before.ToString("R", ic)}->removed");
                }
            }

            if (reductions.Count > 0)
            {
                ParsekLog.Info(Tag,
                    "BuildRoute: costManifestReducedByHarvest=[" +
                    string.Join(",", reductions) + "]");
            }
        }

        /// <summary>
        /// True for the surface situations (<c>Vessel.Situations</c> LANDED=1,
        /// SPLASHED=2, PRELAUNCH=4). Used to classify the harvest-origin
        /// display endpoint from <c>RouteHarvestWindow.SituationAtOpen</c>;
        /// -1 (unknown) and the flight/orbit situations read as non-surface.
        /// </summary>
        internal static bool IsSurfaceSituation(int situation)
        {
            return situation > 0 && (situation & 0x7) != 0;
        }

        /// <summary>
        /// (CRE-5) True when the recorded dock UT lies STRICTLY inside the rendered
        /// <c>[rootLaunchUT .. undockUT]</c> span (dock after launch, before undock).
        /// Strict on both ends because the dock is a mid-flight event: a dock at the
        /// exact launch or undock instant is a degenerate window the loop clock
        /// cannot deliver from. Any NaN / infinity input is rejected. This is a
        /// fail-fast subset of <c>RouteLoopClock.IsDockUTInSpan</c>'s inclusive
        /// <c>[SpanStartUT, SpanEndUT]</c> check, so every dock this accepts the
        /// clock also accepts.
        /// </summary>
        internal static bool IsDockUTWithinSpan(double dockUT, double rootLaunchUT, double undockUT)
        {
            if (double.IsNaN(dockUT) || double.IsInfinity(dockUT)
                || double.IsNaN(rootLaunchUT) || double.IsInfinity(rootLaunchUT)
                || double.IsNaN(undockUT) || double.IsInfinity(undockUT))
            {
                return false;
            }
            return dockUT > rootLaunchUT && dockUT < undockUT;
        }

        /// <summary>
        /// The span <see cref="BuildRoute"/> builds for <paramref name="analysis"/>: the last
        /// stop's dock minus the span start (the origin undock on a mid-tree or stop-start
        /// run, else the tree root's start, else the source's start). NaN when the analysis
        /// is not eligible or has no stop. A trim and a creation with a trim choice size the
        /// interval they hand the builder from it, so the builder keeps the cadence
        /// multiplier N they ask for.
        /// </summary>
        internal static double ResolveRunSpanSeconds(RouteAnalysisResult analysis, RecordingTree tree)
        {
            if (analysis == null || !analysis.IsEligible || analysis.SourceRecording == null)
                return double.NaN;
            List<RouteAnalysisStop> stops = ResolveAnalysisStops(analysis);
            RouteConnectionWindow last = stops[stops.Count - 1].ConnectionWindow;
            if (last == null)
                return double.NaN;
            double spanStartUT;
            if (analysis.StartKind == RouteStartKind.Harvest)
            {
                if (!(analysis.HarvestStartUT > 0.0))
                    return double.NaN;
                spanStartUT = analysis.HarvestStartUT;
            }
            else if (analysis.IsMidTreeDockedOrigin)
            {
                if (analysis.OriginConnectionWindow == null)
                    return double.NaN;
                spanStartUT = analysis.OriginConnectionWindow.UndockUT;
            }
            else if (tree?.Recordings != null
                && !string.IsNullOrEmpty(tree.RootRecordingId)
                && tree.Recordings.TryGetValue(tree.RootRecordingId, out Recording root)
                && root != null)
            {
                spanStartUT = root.StartUT;
            }
            else
            {
                spanStartUT = analysis.SourceRecording.StartUT;
            }
            return last.DockUT - spanStartUT;
        }

        /// <summary>
        /// M4a (plan D4): resolve the ordered per-stop analysis collection. A1
        /// fills <see cref="RouteAnalysisResult.Stops"/> ascending by DockUT for
        /// every Eligible production result. When the list is null/empty (the
        /// pure-logic RouteBuilder tests construct results with only the scalar
        /// fields), synthesize a SINGLE stop mirroring the scalar
        /// <c>ConnectionWindow</c> + manifests, so a single-window analysis builds
        /// the same byte-identical single-stop route as the pre-A2 code. Always
        /// returns at least one entry (the caller has already passed the
        /// <see cref="RouteAnalysisResult.IsEligible"/> + non-null-source gates,
        /// and the scalar <c>ConnectionWindow</c> is the eligibility proof).
        /// </summary>
        internal static List<RouteAnalysisStop> ResolveAnalysisStops(RouteAnalysisResult analysis)
        {
            if (analysis.Stops != null && analysis.Stops.Count > 0)
                return analysis.Stops;

            // A2 review fold: greppable trace for the scalar-fallback collapse.
            // Production AnalyzeWindows always sets a non-empty Stops on an
            // Eligible result, so this branch is normally test-only; if it ever
            // fires in production it means an Eligible result reached the builder
            // with no per-stop list, which would silently build a single anchor
            // stop. Logging it leaves a trace instead of a silent collapse.
            ParsekLog.Verbose(Tag,
                "RouteBuilder: analysis.Stops empty - synthesizing one stop from scalar fields "
                + "(expected only for scalar-only analysis results / tests).");

            return new List<RouteAnalysisStop>
            {
                new RouteAnalysisStop
                {
                    ConnectionWindow = analysis.ConnectionWindow,
                    ResourceDeliveryManifest = analysis.ResourceDeliveryManifest,
                    InventoryDeliveryManifest = analysis.InventoryDeliveryManifest,
                    ResourceLoadManifest = analysis.ResourceLoadManifest,
                    InventoryLoadManifest = analysis.InventoryLoadManifest,
                    EndpointAtDock = analysis.ConnectionWindow != null
                            && analysis.ConnectionWindow.EndpointAtDock.HasValue
                        ? analysis.ConnectionWindow.EndpointAtDock.Value
                        : default(RouteEndpoint),
                    DockUT = analysis.ConnectionWindow != null
                        ? analysis.ConnectionWindow.DockUT
                        : double.NaN,
                    SourceRecording = analysis.SourceRecording
                }
            };
        }

        /// <summary>
        /// M4a (plan D4): best-effort 0-based index of a stop's source recording
        /// in the route's ordered <paramref name="recordingIds"/> (the member set,
        /// sorted by TreeOrder then id). The index is the member-recording whose
        /// completion triggers the stop's firing window. Returns <c>-1</c> when the
        /// source recording id is missing or absent from the member set (the firing
        /// path still resolves the stop by DockUT, A3; this is the codec / display
        /// projection only).
        /// </summary>
        internal static int ResolveSegmentIndexBefore(
            List<string> recordingIds, Recording sourceRecording)
        {
            if (recordingIds == null || sourceRecording == null
                || string.IsNullOrEmpty(sourceRecording.RecordingId))
                return -1;
            for (int i = 0; i < recordingIds.Count; i++)
            {
                if (string.Equals(recordingIds[i], sourceRecording.RecordingId, StringComparison.Ordinal))
                    return i;
            }
            return -1;
        }

        private static string DefaultIdFactory()
        {
            return Guid.NewGuid().ToString("N");
        }
    }
}
