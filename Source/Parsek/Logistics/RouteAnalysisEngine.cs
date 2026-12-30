using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek.Logistics
{
    internal enum RouteAnalysisStatus
    {
        Eligible = 0,
        MissingRouteProof = 1,
        MultipleConnectionWindows = 2,
        NoDeliveryManifest = 3,
        MixedPickupDelivery = 4,
        MissingEndpointProof = 5,
        /// <summary>
        /// M1 workflow rejection (design D7): the run's ORIGIN recording proves
        /// neither a KSC launch (no Kerbin launch site) nor a start-docked
        /// origin partner (no <see cref="RouteOriginProof"/> pid), so it started
        /// undocked with cargo already aboard and the cargo's source was never
        /// witnessed. Append-only value.
        /// </summary>
        UndockedStartOrigin = 6,
        /// <summary>
        /// M2 gain-side flow closure (plan D6): the transport GAINED a
        /// resource between the run start and the dock with no witnessed
        /// source (no harvest window covers it). Only emitted when the
        /// transport lineage carries complete run manifests (the presence
        /// gate); legacy recordings can never produce it. The reject detail
        /// names the resource and the gained/harvested quantities
        /// (<see cref="RouteAnalysisResult.RejectDetail"/>). Append-only value.
        /// </summary>
        UntrackedCargoGain = 7,
        /// <summary>
        /// M3 flow-closure rejection (plan D3): the full-run cargo balance does
        /// NOT close - the transport ended this run with MORE of a resource than
        /// ever arrived (launched + loaded + harvested - delivered &lt; residual),
        /// i.e. over-delivery / phantom cargo. A POSITIVE balancing slack
        /// (legitimate consumption / burn) never produces this. Only emitted on
        /// the harvest-data path (the closure is presence-gated on complete run
        /// manifests, OQ2); the window-direction classification still admits the
        /// pickup window-locally even when this validation is skipped. The
        /// reject detail names the resource and the unaccounted quantity
        /// (<see cref="RouteAnalysisResult.RejectDetail"/>, mirrors
        /// <see cref="UntrackedCargoGain"/>). Append-only value.
        /// </summary>
        FlowDoesNotClose = 8,
        /// <summary>
        /// (M-MIS-5 P2a detection + P2b acceptance) The DEGENERATE remainder of
        /// the undock -> undock shuttle family. The SUPPORTED shape - an
        /// undocked-start tree whose run begins at a fully recorded docked-origin
        /// window (dock, then undock, both recorded, strictly before the first
        /// stop's dock) - is ACCEPTED since P2b
        /// (<see cref="RouteAnalysisEngine.IsSupportedMidTreeDockedOrigin"/>
        /// stands both undocked-start gates down). Every OTHER recognizably
        /// shuttle-shaped run still rejects with this status, emitted at BOTH
        /// undocked-start reject sites (the non-harvest gate and the
        /// harvest-refined gate, verdict C6) by
        /// <see cref="RouteAnalysisEngine.ClassifyStartTrimShuttle"/>: no
        /// committed tree (the legacy single-recording analysis path cannot
        /// derive the start trim), an origin window overlapping the next stop's
        /// dock, or the mid-tree-origin-proof variant (a source-path leg that
        /// started docked at a depot before the run's first witnessed dock).
        /// <see cref="RouteAnalysisResult.RejectDetail"/> names the recognized
        /// origin dock UT. Append-only value; parses forward-compatibly.
        /// </summary>
        MidRecordingStartTrimUnsupported = 9,
        /// <summary>
        /// Claw-producer rejection (design-logistics-claw-producer.md 2.2): a
        /// completed connection window carries a <see cref="RouteConnectionKind"/>
        /// that is neither <see cref="RouteConnectionKind.DockingPort"/> nor
        /// <see cref="RouteConnectionKind.Grapple"/>. Capture stamps Unknown for
        /// unrecognized (modded) coupling producers, and the codec yields Unknown
        /// for unparseable stored values, so both fail closed here instead of
        /// being analyzed as docks. The reject detail names the kind
        /// (<see cref="RouteAnalysisResult.RejectDetail"/>). Pre-claw recordings
        /// are stamped DockingPort and can never produce this. Append-only value.
        /// </summary>
        UnsupportedConnectionKind = 10,
        /// <summary>
        /// The whole flight analyses, but its last stop receives nothing: it only gives (owner
        /// ruling 2026-12-29). A flight on which no stop receives cargo is not offered; one that
        /// delivered earlier is offered up to its last delivery
        /// (<see cref="RouteTrimService.TrimOfferSearch"/>). Never emitted for a stored route
        /// (<see cref="RouteAnalysisEngine.AnalyzeTree"/>). Append-only value.
        /// </summary>
        LastStopOnlyLoads = 11
    }

    /// <summary>
    /// Controls whether <see cref="RouteAnalysisEngine"/> emits its per-call
    /// INFO diagnostics. One-shot callers (commit-time / the Create Route dialog)
    /// use <see cref="Diagnostic"/>; the ~1/second candidate sweep
    /// (<see cref="RouteCandidateFinder.DeriveCandidates"/>) uses <see cref="Quiet"/>
    /// and logs a single rate-appropriate batch summary instead, so the per-tree
    /// rejection lines do not spam the log on every poll.
    /// </summary>
    internal enum RouteAnalysisLogMode
    {
        Diagnostic = 0,
        Quiet = 1
    }

    /// <summary>
    /// M4a per-stop analysis result (plan D2): one entry per accepted connection
    /// window across the source-path recordings, ordered ascending by
    /// <see cref="DockUT"/>. Carries the per-window manifests + the resolved
    /// endpoint + the source recording the window lives on. The run-level
    /// singletons on <see cref="RouteAnalysisResult"/> (HarvestedManifest /
    /// IsHarvestOrigin / FirstHarvestWindow) stay run-level; the per-window
    /// terms move here. A single-window run produces exactly one stop whose
    /// values are byte-identical to the run-level scalar fields (which are
    /// populated from the FIRST/anchor window), so every existing scalar
    /// consumer keeps compiling and a single-window run is unchanged.
    ///
    /// Scope boundary (A1): RouteBuilder and every other consumer still read the
    /// SCALAR fields, so a multi-window run still builds a single-stop route for
    /// now; consuming this list to build N stops is Phase A2.
    /// </summary>
    internal sealed class RouteAnalysisStop
    {
        public RouteConnectionWindow ConnectionWindow;
        public Dictionary<string, double> ResourceDeliveryManifest;
        public List<InventoryPayloadItem> InventoryDeliveryManifest;
        public Dictionary<string, double> ResourceLoadManifest;
        public List<InventoryPayloadItem> InventoryLoadManifest;
        /// <summary>The resolved endpoint at this window's dock (window.EndpointAtDock.Value).</summary>
        public RouteEndpoint EndpointAtDock;
        /// <summary>This window's recorded dock UT - the per-stop firing phase + the stop sort key.</summary>
        public double DockUT;
        /// <summary>The source recording this window lives on (varies per stop in AnalyzeTree).</summary>
        public Recording SourceRecording;

        /// <summary>
        /// Every dock of this stop's visit, in dock order (todo A7: several docks at one
        /// vessel are one stop; <see cref="ConnectionWindow"/> is the first). One entry for
        /// a single dock. In memory only, never stored. Null on a stop a trimmed analysis
        /// built before visits applied to it.
        /// </summary>
        public List<RouteConnectionWindow> MemberWindows;

        /// <summary>The source recording of each <see cref="MemberWindows"/> entry.</summary>
        public List<Recording> MemberSources;
    }

    internal sealed class RouteAnalysisResult
    {
        public RouteAnalysisStatus Status;
        public Recording SourceRecording;
        public RouteConnectionWindow ConnectionWindow;
        public Dictionary<string, double> ResourceDeliveryManifest;
        public List<InventoryPayloadItem> InventoryDeliveryManifest;

        /// <summary>
        /// M4a per-stop collection (plan D2): every accepted connection window
        /// across the source path, ordered ascending by
        /// <see cref="RouteAnalysisStop.DockUT"/>. Populated on an Eligible
        /// multi-window run (and on a single-window run, with one entry). The
        /// scalar fields above mirror the FIRST/anchor stop, so single-window
        /// runs and every existing scalar consumer are unchanged. Null on every
        /// reject status.
        /// </summary>
        public List<RouteAnalysisStop> Stops;

        /// <summary>
        /// M3 pickup-direction load manifest (plan D2/D8): per routable resource
        /// name, <c>loaded = min(endpointLoss, transportGain)</c> over the
        /// connection window - the exact sign-flip mirror of
        /// <see cref="ResourceDeliveryManifest"/>. Cargo that flowed FROM the
        /// endpoint ONTO the transport across the window. Excludes
        /// undefined / non-routable names exactly as the delivery manifest does
        /// (admission direction). Null when the window carries no resource
        /// pickup; parallel to the delivery manifest, set on an Eligible window
        /// that is pure-pickup or mixed.
        /// </summary>
        public Dictionary<string, double> ResourceLoadManifest;

        /// <summary>
        /// M3 inventory pickup load manifest (plan D7/D8, Phase 5): per
        /// <see cref="InventoryPayloadItem.IdentityHash"/> (the KIND key), the sign-flip mirror
        /// of <see cref="InventoryDeliveryManifest"/> -
        /// <c>loaded = min(endpointLoss, transportGain)</c> stored-part copies
        /// that flowed FROM the endpoint ONTO the transport across the window,
        /// identity carried intact. Inventory closure is WINDOW-LOCAL (OQ3): an
        /// unwitnessed transport inventory gain (gained on the transport with no
        /// matching endpoint loss) fails closed inside
        /// <see cref="HasUnwitnessedInventoryGain"/> and the window rejects
        /// <see cref="RouteAnalysisStatus.MixedPickupDelivery"/> rather than
        /// admitting a phantom load term. Null when the window carries no
        /// inventory pickup; parallel to the resource load manifest, set on an
        /// Eligible window that loads inventory (pure-pickup or mixed).
        /// </summary>
        public List<InventoryPayloadItem> InventoryLoadManifest;

        /// <summary>
        /// Optional reject quantifier (M2, plan finding 12), e.g.
        /// <c>"Ore: 120.0 gained, 100.0 harvested"</c> for
        /// <see cref="RouteAnalysisStatus.UntrackedCargoGain"/>. Threaded
        /// through <see cref="RouteNearMiss.RejectDetail"/> and
        /// <c>RouteCreationFormatters.FormatRejectMessage(status, detail)</c>
        /// so the near-miss list shows the unaccounted amount. Null for every
        /// status that carries no quantity.
        /// </summary>
        public string RejectDetail;

        /// <summary>
        /// Witnessed harvested totals per resource over the checked span
        /// (windows + bridged boundary deltas), populated only when the M2
        /// gain check ENGAGED (complete run manifests on the whole transport
        /// lineage). Null on the legacy path. Feeds the D8 CostManifest
        /// reduction in <c>RouteBuilder</c>.
        /// </summary>
        public Dictionary<string, double> HarvestedManifest;

        /// <summary>
        /// <see cref="HarvestedManifest"/> limited to what the converters could
        /// plausibly produce (HARVEST-ROUTE-PLAUSIBILITY-CAP), set beside it on an
        /// Eligible result. <c>RouteBuilder</c> credits harvest per run from this:
        /// a harvest-origin route's delivery and the D8 debit reduction.
        /// </summary>
        public Dictionary<string, double> PlausibleHarvestedManifest;

        /// <summary>
        /// What the harvest windows can miss at their edges per run
        /// (<see cref="HarvestGainCheckResult.HarvestEdgeSlack"/>), set beside
        /// <see cref="PlausibleHarvestedManifest"/>. <c>RouteBuilder</c> reads it to drop a
        /// depot debit that is only such a missed frame
        /// (ROUTE-REFINED-CARGO-FRAME-RESIDUE); it never enlarges a harvest credit.
        /// </summary>
        public Dictionary<string, double> HarvestEdgeSlack;

        /// <summary>
        /// The input the transport's converters turned into route cargo per run
        /// (owner ruling 2026-12-19, "Charge the converted input"; an ISRU refinery's
        /// Ore that became the delivered LiquidFuel), scaled by each window's
        /// plausible share of its output. The converters' output is harvest, so the
        /// route's source pays for this input instead: <c>RouteBuilder</c> adds it to a
        /// single-stop docked origin's debit before the D8 harvest reduction (harvest of
        /// the same resource, ore the run mined itself, pays for it first). On a Default
        /// depot draw and a stop start the provenance clamp draws it per stop instead
        /// (<see cref="RouteProvenanceClampStop.ConvertedBefore"/>); this field then
        /// reports the total. Null on the legacy path and when nothing was converted
        /// is read as empty.
        /// </summary>
        public Dictionary<string, double> ConvertedInputManifest;

        /// <summary>Resources whose witnessed harvest the plausibility bound lowered; null when the gain check did not engage.</summary>
        public List<HarvestCapEntry> HarvestCaps;

        /// <summary>
        /// True when the run started undocked (no KSC launch, no start-docked
        /// proof) but EVERY delivered resource is fully covered by witnessed
        /// harvest (plan D6 refined gate): the run is Eligible as a
        /// HARVEST-ORIGIN route (D7) - the environment, not a depot, supplied
        /// the cargo.
        /// </summary>
        public bool IsHarvestOrigin;

        /// <summary>
        /// Earliest in-span harvest window (by StartUT) on the transport
        /// lineage; its open-time location is the D7 harvest-origin display
        /// endpoint. Null when the gain check did not engage or no window
        /// fell inside the checked span.
        /// </summary>
        public RouteHarvestWindow FirstHarvestWindow;

        /// <summary>
        /// (M-MIS-5 P2b) True when the run's tree roots mid-flight (no KSC
        /// launch, no start-docked proof) but the run begins at a recorded
        /// docked-origin window - the undock-&gt;undock shuttle family. The
        /// FIRST (min-DockUT) connection window is the ORIGIN, not a stop:
        /// <see cref="Stops"/> excludes it, the route's rendered span starts
        /// at its UndockUT (OQ1: ORIGIN UNDOCK), and the origin endpoint
        /// resolves from its dock-time endpoint proof. False on every other
        /// shape and every reject.
        /// </summary>
        public bool IsMidTreeDockedOrigin;

        /// <summary>
        /// (M-MIS-5 P2b) The origin connection window of a mid-tree
        /// docked-origin run (the FIRST window, dropped from
        /// <see cref="Stops"/>). Null unless <see cref="IsMidTreeDockedOrigin"/>.
        /// </summary>
        public RouteConnectionWindow OriginConnectionWindow;

        /// <summary>
        /// (M-MIS-5 P2b) The recording the origin connection window lives on
        /// (the dock-merged child at the origin depot). RouteBuilder adds it to
        /// the route's SourceRefs as the origin-binding carrier. Null unless
        /// <see cref="IsMidTreeDockedOrigin"/>.
        /// </summary>
        public Recording OriginSourceRecording;

        /// <summary>
        /// Every dock of the origin visit of a mid-tree docked-origin run, in dock order
        /// (todo A7); <see cref="OriginConnectionWindow"/> is its LAST, whose undock starts
        /// the loop. Null unless <see cref="IsMidTreeDockedOrigin"/> on the default path.
        /// </summary>
        public List<RouteConnectionWindow> OriginVisitWindows;

        /// <summary>
        /// The start the analysis was asked for (plan-route-loop-start-choice.md
        /// 2.1). Default on every analysis made without a trim choice.
        /// </summary>
        public RouteStartKind StartKind;

        /// <summary>The chosen start window's id on a Stop start; null otherwise.</summary>
        public string StartWindowId;

        /// <summary>
        /// The chosen end window's id when the analysis was asked to end the loop
        /// at that stop (windows after it ignored), or the window the loop really
        /// ends at when the provenance clamp dropped the stops after it
        /// (<see cref="EndWindowDerived"/>); null otherwise.
        /// </summary>
        public string EndWindowId;

        /// <summary>
        /// True when <see cref="EndWindowId"/> was not asked for: the choice named
        /// no end, but the clamp left nothing to do at the flight's last stops, so
        /// the loop ends at an earlier stop and the route names it.
        /// </summary>
        public bool EndWindowDerived;

        /// <summary>
        /// Why a trimmed analysis refused, as a short machine token (for example
        /// <c>start-window-no-load</c> or <c>no-delivery-after-clamp</c>). Null on
        /// every eligible analysis and on every untrimmed one but
        /// <see cref="RouteAnalysisStatus.LastStopOnlyLoads"/>. A trim refusal
        /// reuses an existing <see cref="Status"/> (shape refusals
        /// <see cref="RouteAnalysisStatus.MidRecordingStartTrimUnsupported"/>,
        /// cargo refusals <see cref="RouteAnalysisStatus.NoDeliveryManifest"/>),
        /// so the near-miss surfaces keep their closed status set.
        /// </summary>
        public string TrimRefusalReason;

        /// <summary>
        /// Stop start: what the provenance clamp draws from the start depot's
        /// witnessed load per run (plan 2.3), the route's CostManifest. Null
        /// unless <see cref="StartKind"/> is Stop and eligible.
        /// </summary>
        public Dictionary<string, double> OriginDrawManifest;

        /// <summary>Stored-part mirror of <see cref="OriginDrawManifest"/>.</summary>
        public List<InventoryPayloadItem> OriginDrawInventory;

        /// <summary>
        /// Default start with a docked origin (start-docked proof or mid-tree
        /// docked origin) and two or more stops: what the provenance clamp draws
        /// from the depot per run over EVERY stop, the route's CostManifest
        /// (todo ROUTE-DEPOT-DEBIT-FIRST-STOP-ONLY). Null on every other result,
        /// where the builder keeps the first stop's delivery rule.
        /// </summary>
        public Dictionary<string, double> DefaultDepotDrawManifest;

        /// <summary>Stored-part mirror of <see cref="DefaultDepotDrawManifest"/>.</summary>
        public List<InventoryPayloadItem> DefaultDepotDrawInventory;

        /// <summary>
        /// Harvest start: T, the first contributing harvest window's StartUT, where
        /// the loop and the route span begin (plan 2.4). -1 unless
        /// <see cref="StartKind"/> is Harvest and eligible.
        /// </summary>
        public double HarvestStartUT = -1.0;

        public bool IsEligible => Status == RouteAnalysisStatus.Eligible;
    }

    /// <summary>
    /// Result of <see cref="RouteAnalysisEngine.ClassifyStartTrimShuttle"/>
    /// (M-MIS-5 P2a). <see cref="IsShuttleFamily"/> is true when an
    /// undocked-start run is recognizably the shuttle shape (a docked origin
    /// window preceding the run start, mid-tree);
    /// <see cref="OriginDockUT"/> names the recognized docked-origin moment and
    /// <see cref="Signal"/> the recognizer that fired
    /// (<c>preceding-window</c> or <c>mid-tree-origin-proof</c>).
    /// </summary>
    internal sealed class StartTrimShuttleDetection
    {
        public bool IsShuttleFamily;
        public double OriginDockUT = double.NaN;
        public string Signal;
    }

    /// <summary>
    /// Result of <see cref="RouteAnalysisEngine.ComputeFlowClosure"/> (M3, plan
    /// D3). The full-run cargo balance per resource:
    /// <c>consumed := launched + Sum(loaded) + Sum(harvested) - Sum(delivered) - residual</c>.
    /// <see cref="Closes"/> is false ONLY when some resource's pre-clamp slack
    /// (<c>consumed</c>) is &lt; -<see cref="RouteHarvestAnalysis.GainEpsilon"/>
    /// (over-delivery / phantom cargo: the transport ended with more than ever
    /// arrived). A POSITIVE slack is legitimate consumption and closes. On a
    /// non-closing result the offending fields name the FIRST offending
    /// resource (ordinal order, deterministic) and the formatted detail string.
    /// </summary>
    internal sealed class FlowClosureResult
    {
        public bool Closes;
        public string OffendingResource;
        /// <summary>The unaccounted (over-delivered) quantity, a positive magnitude.</summary>
        public double UnaccountedQuantity;
        /// <summary>Formatted reject detail, e.g. "Ore: 30.0 over-delivered".</summary>
        public string RejectDetail;

        internal static FlowClosureResult Closed()
        {
            return new FlowClosureResult { Closes = true };
        }
    }

    /// <summary>
    /// Proof verification for Supply Runs: which committed recording carries a
    /// complete dock-deliver-undock <see cref="RouteConnectionWindow"/>, and what
    /// its delivery manifest is. This pass verifies PROOF only — it does NOT scan
    /// trajectory geometry. The backing-mission render geometry (the
    /// <c>[launch .. undock]</c> interval selection + member-recording set) is
    /// owned by <see cref="RouteBackingMission"/>, derived from the window's
    /// <c>UndockUT</c> + the tree root launch. (design §0: "geometry no longer
    /// scanned bespoke; proof verification unchanged".)
    /// </summary>
    internal static partial class RouteAnalysisEngine
    {
        private const double ResourceEpsilon = 1e-9;

        /// <summary>
        /// Whether the flight of <paramref name="tree"/>, or the part of it
        /// <paramref name="trim"/> names, can be a supply route, and what it would carry.
        /// <paramref name="storedWhole"/> is true when a route already repeats the whole flight:
        /// such a route is read as it was made, also when its last stop only gives.
        /// </summary>
        internal static RouteAnalysisResult AnalyzeTree(
            RecordingTree tree,
            RouteAnalysisLogMode logMode = RouteAnalysisLogMode.Diagnostic,
            RouteTrimChoice trim = null,
            bool storedWhole = false)
        {
            tree = tree?.WithoutUndockedHalves();
            RouteAnalysisResult reject = TryCollectOrderedWindows(tree, logMode,
                out List<WindowOnRecording> ordered, out Recording originRec, out HashSet<string> sourcePathIds);
            if (reject != null)
                return reject;

            // A trim choice other than Default takes its own path; Default (or
            // no choice) runs exactly the untrimmed analysis.
            if (!RouteTrimChoice.IsDefaultChoice(trim))
                return AnalyzeTrimmed(ordered, originRec, tree, sourcePathIds, trim, logMode);

            RouteAnalysisResult whole = AnalyzeWindows(ordered, originRec, tree, sourcePathIds, logMode);
            return storedWhole ? whole : RefuseLoadingEnd(whole, tree, logMode);
        }

        /// <summary>
        /// A new route must end at a stop that receives cargo (owner ruling 2026-12-29), the rule
        /// every trimmed route keeps (<see cref="CheckLoopEnd"/>): the eligible whole-flight
        /// analysis <paramref name="whole"/> is refused when its last stop only gives.
        /// </summary>
        private static RouteAnalysisResult RefuseLoadingEnd(
            RouteAnalysisResult whole, RecordingTree tree, RouteAnalysisLogMode logMode)
        {
            if (!whole.IsEligible || whole.Stops == null || whole.Stops.Count == 0)
                return whole;
            RouteAnalysisStop last = whole.Stops[whole.Stops.Count - 1];
            if (StopDelivers(last))
                return whole;
            Diag(logMode,
                $"RouteAnalysis rejected: the last stop only loads tree={tree.Id ?? "<none>"} " +
                $"source={last.SourceRecording?.RecordingId ?? "<none>"} " +
                $"window={last.ConnectionWindow?.WindowId ?? "<none>"} " +
                $"stops={whole.Stops.Count.ToString(CultureInfo.InvariantCulture)}");
            return new RouteAnalysisResult
            {
                Status = RouteAnalysisStatus.LastStopOnlyLoads,
                SourceRecording = last.SourceRecording,
                ConnectionWindow = last.ConnectionWindow,
                TrimRefusalReason = TrimRefusal.EndStopDeliversNothing
            };
        }

        /// <summary>
        /// Every completed window of the tree's source path in dock order, read from the
        /// ship's side, with the recording the flight's origin is read from. Returns the
        /// reject when there is none or they cannot be ordered, else null.
        /// </summary>
        private static RouteAnalysisResult TryCollectOrderedWindows(
            RecordingTree tree, RouteAnalysisLogMode logMode,
            out List<WindowOnRecording> ordered, out Recording originRec, out HashSet<string> sourcePathIds)
        {
            ordered = null;
            originRec = null;
            sourcePathIds = null;
            if (tree?.Recordings == null || tree.Recordings.Count == 0)
                return MissingProof(logMode);

            sourcePathIds = CollectSourcePathRecordingIds(tree);
            if (sourcePathIds == null || sourcePathIds.Count == 0)
                return MissingProof(logMode);

            // M4a (plan D1): collect EVERY completed window across the source-path
            // recordings, then order them by DockUT. AnalyzeTree iterates an
            // UNORDERED HashSet, so the sort is mandatory for a deterministic stop
            // order. The legacy "second window -> MultipleConnectionWindows" reject
            // is re-purposed (D1) to fire ONLY on genuinely-unorderable windows
            // (duplicate or NaN DockUT).
            var windows = new List<WindowOnRecording>();
            foreach (string recordingId in sourcePathIds)
            {
                if (!tree.Recordings.TryGetValue(recordingId, out Recording rec))
                    continue;
                if (rec?.RouteConnectionWindows == null)
                    continue;

                for (int i = 0; i < rec.RouteConnectionWindows.Count; i++)
                {
                    RouteConnectionWindow candidate = rec.RouteConnectionWindows[i];
                    if (!RouteSplitStay.IsClosedOnPath(tree, sourcePathIds, rec, candidate))
                        continue;
                    windows.Add(new WindowOnRecording { Source = rec, Window = candidate });
                }
            }

            if (windows.Count == 0)
                return MissingProof(logMode);

            if (!TryOrderWindows(windows, logMode, $"tree={tree.Id ?? "<none>"}",
                    out ordered, out RouteAnalysisResult unorderable))
                return unorderable;

            // Resolve the ORIGIN recording for the workflow gate: the tree ROOT
            // (the launch carries LaunchSiteName / StartBodyName / the
            // RouteOriginProof) when it resolves, else the anchor source (the
            // legacy single-recording case where the source IS the root). Same
            // walk as RouteCreationFormatters.ResolveOriginIdentity so the gate
            // and the display classification cannot diverge.
            originRec = ordered[0].Source;
            if (!string.IsNullOrEmpty(tree.RootRecordingId)
                && tree.Recordings.TryGetValue(tree.RootRecordingId, out Recording rootRec)
                && rootRec != null)
            {
                originRec = rootRec;
            }
            ordered = ReadFromTheShipsSide(ordered, originRec, logMode);
            return null;
        }

        /// <summary>
        /// Refuses a flight that left an earlier dock without the undock being recorded on
        /// that dock's window. Capture leaves a window open when it cannot tell what the stay
        /// moved (<see cref="RouteSplitStay"/>: another ship docked during the stay, the dock was
        /// already committed) and flights recorded before it looked past the recording that ends
        /// at the undock hold open ones too. The stop would silently drop out of the route: cargo
        /// taken on there would read as aboard from the start and cost nothing. Reads
        /// <see cref="RouteAnalysisStatus.UntrackedCargoGain"/> with its own detail.
        /// <para>An open window stays legal when no completed dock of the loop follows it (the
        /// ship is still docked at the end of the flight, or the loop ends earlier;
        /// <paramref name="ordered"/> holds no dock after the chosen end), when no later
        /// transport is a ship that left it (<see cref="CameFromOpenDock"/>), and when it was
        /// docked before <paramref name="loopStartUT"/>, the dock of the depot the loop starts at
        /// (that depot pays for what is delivered) or the mining start: the loop does not hold
        /// it. Negative infinity for a loop that starts with the flight. A window with no dock
        /// time cannot be placed, so it is only logged.</para>
        /// </summary>
        private static RouteAnalysisResult CheckUnclosedWindows(
            RecordingTree tree, HashSet<string> sourcePathIds,
            List<WindowOnRecording> ordered, double loopStartUT, RouteAnalysisLogMode logMode)
        {
            if (tree?.Recordings == null || sourcePathIds == null)
                return null;
            foreach (string recordingId in sourcePathIds)
            {
                if (!tree.Recordings.TryGetValue(recordingId, out Recording rec)
                    || rec?.RouteConnectionWindows == null)
                    continue;
                for (int i = 0; i < rec.RouteConnectionWindows.Count; i++)
                {
                    RouteConnectionWindow open = rec.RouteConnectionWindows[i];
                    if (open == null || open.DockUT < loopStartUT
                        || RouteSplitStay.IsClosedOnPath(tree, sourcePathIds, rec, open))
                        continue;
                    if (double.IsNaN(open.DockUT))
                    {
                        Diag(logMode,
                            $"RouteAnalysis: dock with no recorded undock and no time, not checked tree={tree.Id ?? "<none>"} " +
                            $"source={rec.RecordingId ?? "<none>"} window={open.WindowId ?? "<none>"}");
                        continue;
                    }
                    for (int w = 0; w < ordered.Count; w++)
                    {
                        RouteConnectionWindow later = ordered[w].Window;
                        if (!(later.DockUT > open.DockUT) || !CameFromOpenDock(open, later))
                            continue;
                        Diag(logMode,
                            $"RouteAnalysis rejected: dock with no recorded undock tree={tree.Id ?? "<none>"} " +
                            $"source={rec.RecordingId ?? "<none>"} window={open.WindowId ?? "<none>"} " +
                            $"dockUT={open.DockUT.ToString("R", CultureInfo.InvariantCulture)} " +
                            $"laterWindow={later.WindowId ?? "<none>"} " +
                            $"laterDockUT={later.DockUT.ToString("R", CultureInfo.InvariantCulture)}");
                        return new RouteAnalysisResult
                        {
                            Status = RouteAnalysisStatus.UntrackedCargoGain,
                            SourceRecording = rec,
                            ConnectionWindow = open,
                            RejectDetail = "an earlier dock has no recorded undocking"
                        };
                    }
                }
            }
            return null;
        }

        /// <summary>
        /// True when the transport of the dock <paramref name="later"/> is one of the two
        /// vessels of the open window <paramref name="open"/> after they parted, read from the
        /// part ids. False when it is another ship (none of its parts were in that dock), and
        /// when the pair never parted: it holds the whole docked-to vessel together with the
        /// ship that docked to it (a payload picked up by docking and carried on; the ship may
        /// have dropped stages since). A part of that ship on the other side of
        /// <paramref name="later"/> means they did part: the ship left a module there and the
        /// station was flown back to it, or a stage it dropped is docked to again. What went
        /// away with it was never recorded, and the part ids do not tell which half is the
        /// ship. A part list of <paramref name="open"/>, or the transport list of
        /// <paramref name="later"/>, missing reads true: it cannot be ruled out. Pure.
        /// </summary>
        internal static bool CameFromOpenDock(RouteConnectionWindow open, RouteConnectionWindow later)
        {
            List<uint> ship = open?.TransportPartPersistentIds;
            List<uint> far = open?.EndpointPartPersistentIds;
            List<uint> carrier = later?.TransportPartPersistentIds;
            if (ship == null || ship.Count == 0 || far == null || far.Count == 0
                || carrier == null || carrier.Count == 0)
                return true;
            var parts = new HashSet<uint>(carrier);
            bool holdsShip = parts.Overlaps(ship);
            if (!holdsShip && !parts.Overlaps(far))
                return false;
            return !(holdsShip && parts.IsSupersetOf(far))
                || RouteVisits.PartSetsIntersect(ship, later.EndpointPartPersistentIds);
        }

        /// <summary>
        /// A completed connection window paired with the recording it lives on
        /// (M4a). In <see cref="AnalyzeTree"/> the source recording varies per
        /// window (one dock-merged child per dock); in
        /// <see cref="AnalyzeRecording"/> every window shares the one recording.
        /// </summary>
        private struct WindowOnRecording
        {
            public Recording Source;
            public RouteConnectionWindow Window;
        }

        /// <summary>
        /// M4a window ordering (plan D1): sort the collected completed windows by
        /// <see cref="RouteConnectionWindow.DockUT"/> ascending. The set is
        /// genuinely UNORDERABLE - and rejects
        /// <see cref="RouteAnalysisStatus.MultipleConnectionWindows"/> - when any
        /// window carries a NaN DockUT (no sort key) or two windows share an
        /// identical DockUT (two transfers at the same recorded time cannot be
        /// sequenced). A single window is trivially ordered. Logs a one-line
        /// batch summary of the accepted count + the sorted DockUT order, and the
        /// duplicate/NaN DockUT on the unorderable reject.
        /// </summary>
        private static bool TryOrderWindows(
            List<WindowOnRecording> windows,
            RouteAnalysisLogMode logMode,
            string contextLabel,
            out List<WindowOnRecording> ordered,
            out RouteAnalysisResult unorderable)
        {
            unorderable = null;

            // A single window is trivially ordered and can never be "unorderable"
            // (nothing to order against). Skip the unorderable checks entirely so
            // a single-window run is byte-identical to pre-M4 - including the
            // NaN-DockUT edge, which pre-M4 flowed through analysis (UndockUT, not
            // DockUT, was the IsComplete + warn key) and was rejected later by
            // RouteBuilder, NOT at analysis time.
            if (windows.Count <= 1)
            {
                ordered = windows;
                return true;
            }

            // NaN DockUT -> no deterministic sort key.
            for (int i = 0; i < windows.Count; i++)
            {
                double dut = windows[i].Window.DockUT;
                if (double.IsNaN(dut) || double.IsInfinity(dut))
                {
                    Diag(logMode,
                        $"RouteAnalysis rejected: unorderable windows (non-finite DockUT) {contextLabel} " +
                        $"dockUT={dut.ToString("R", CultureInfo.InvariantCulture)}");
                    ordered = null;
                    unorderable = new RouteAnalysisResult
                    {
                        Status = RouteAnalysisStatus.MultipleConnectionWindows
                    };
                    return false;
                }
            }

            ordered = new List<WindowOnRecording>(windows);
            ordered.Sort((a, b) => a.Window.DockUT.CompareTo(b.Window.DockUT));

            // Duplicate DockUT -> two transfers at the same recorded time, no
            // deterministic ordering between them.
            for (int i = 1; i < ordered.Count; i++)
            {
                if (ordered[i].Window.DockUT == ordered[i - 1].Window.DockUT)
                {
                    Diag(logMode,
                        $"RouteAnalysis rejected: unorderable windows (duplicate DockUT) {contextLabel} " +
                        $"dockUT={ordered[i].Window.DockUT.ToString("R", CultureInfo.InvariantCulture)}");
                    ordered = null;
                    unorderable = new RouteAnalysisResult
                    {
                        Status = RouteAnalysisStatus.MultipleConnectionWindows
                    };
                    return false;
                }
            }

            if (ordered.Count > 1)
            {
                var dockOrder = new List<string>(ordered.Count);
                for (int i = 0; i < ordered.Count; i++)
                    dockOrder.Add(ordered[i].Window.DockUT.ToString("R", CultureInfo.InvariantCulture));
                Diag(logMode,
                    $"RouteAnalysis windows accepted+ordered {contextLabel} count={ordered.Count} " +
                    $"dockOrder=[{string.Join(",", dockOrder)}]");
            }

            return true;
        }

        internal static RouteAnalysisResult AnalyzeRecording(
            Recording recording,
            RouteAnalysisLogMode logMode = RouteAnalysisLogMode.Diagnostic)
        {
            if (recording?.RouteConnectionWindows == null ||
                recording.RouteConnectionWindows.Count == 0)
                return MissingProof(logMode);

            // M4a (plan D1): collect EVERY completed window on this recording,
            // then order by DockUT. The legacy "second window ->
            // MultipleConnectionWindows" reject is re-purposed (D1) to fire only
            // on genuinely-unorderable windows (duplicate or NaN DockUT).
            var windows = new List<WindowOnRecording>();
            for (int i = 0; i < recording.RouteConnectionWindows.Count; i++)
            {
                RouteConnectionWindow candidate = recording.RouteConnectionWindows[i];
                if (candidate == null || !candidate.IsComplete)
                    continue;
                windows.Add(new WindowOnRecording { Source = recording, Window = candidate });
            }

            if (windows.Count == 0)
                return MissingProof(logMode);

            if (!TryOrderWindows(windows, logMode,
                    $"recording={recording.RecordingId ?? "<none>"}",
                    out List<WindowOnRecording> ordered, out RouteAnalysisResult unorderable))
                return unorderable;

            ordered = ReadFromTheShipsSide(ordered, recording, logMode);

            // Single-recording analysis: the recording IS the origin recording.
            // No tree: the M2 gain check engages only when the recording is its
            // own complete lineage (no parent links), else it degrades to the
            // legacy path. No source path either - the mid-tree origin-proof
            // shuttle signal cannot exist on a single recording.
            return AnalyzeWindows(ordered, recording, null, null, logMode);
        }

        /// <summary>
        /// Per-window built manifests + the source recording the window lives on
        /// (M4a). The endpoint-proof gate has already passed; these are the four
        /// admission-direction manifests fed to the per-window direction gates
        /// and (summed across windows) the run-level harvest check + closure.
        /// </summary>
        private struct PerWindowManifests
        {
            public Recording Source;
            public RouteConnectionWindow Window;
            public Dictionary<string, double> Resources;
            public List<InventoryPayloadItem> Inventory;
            public Dictionary<string, double> LoadResources;
            public List<InventoryPayloadItem> LoadInventory;

            /// <summary>
            /// A visit of several docks at one vessel (todo A7, <see cref="RouteVisits"/>):
            /// its member windows in dock order, <see cref="Window"/> / <see cref="Source"/>
            /// being the first and the four manifests the net of all of them. Null for a
            /// single window, which keeps its own manifests untouched.
            /// </summary>
            public List<PerWindowManifests> Members;

            /// <summary>
            /// A visit that moved nothing in total, at a vessel other than the origin: not a
            /// stop (owner decision 3, 2026-12-17). Kept in the visit list so its windows still
            /// pass the stored-part gate.
            /// </summary>
            public bool NonStop;
        }

        /// <summary>
        /// M4a multi-window analysis (plan D2/D3): runs the PER-WINDOW gates
        /// (endpoint-proof, manifest build, unwitnessed-inventory-gain,
        /// no-delivery-AND-no-load) for EVERY window in DockUT order, and the
        /// RUN-LEVEL gates (harvest gain check, undocked-start workflow gate,
        /// untracked-gain verdict, flow closure, refined undocked-start) ONCE
        /// against the ANCHOR (first) window with the harvest "covered" / closure
        /// terms summed across all windows.
        ///
        /// <para><b>Single-window byte-identity:</b> with one window the gate
        /// order is endpoint-proof -> build -> harvest-check ->
        /// undocked(non-harvest) -> inventory-gain -> no-delivery -> untracked ->
        /// closure -> refined-undocked -> eligible, the exact pre-M4 sequence,
        /// fed length-1 lists / a single-window summed load (== the one window's
        /// load). The scalar result fields mirror the anchor stop, so a
        /// single-window run is unchanged.</para>
        ///
        /// <para>The gate ORDER below is the refusal precedence: each step
        /// returns its reject (or null to pass), and the first reject wins. A
        /// step that writes a log line writes it only on the path it decides.</para>
        /// </summary>
        private static RouteAnalysisResult AnalyzeWindows(
            List<WindowOnRecording> ordered,
            Recording originRec,
            RecordingTree tree,
            HashSet<string> sourcePathIds,
            RouteAnalysisLogMode logMode)
        {
            RouteAnalysisResult reject = BuildWindowManifests(
                ordered, logMode, out List<PerWindowManifests> built);
            if (reject != null)
                return reject;

            reject = DropEmptyGrappleWindows(
                ref built, logMode,
                out PerWindowManifests unmatchedGainSkipped, out string unmatchedGainResource);
            if (reject != null)
                return reject;

            reject = CheckEndpointProof(built, logMode);
            if (reject != null)
                return reject;

            // Repeated docks at one vessel (todo A7, plan-route-repeated-docking.md 5.2):
            // the PHYSICAL window list keeps feeding the proof gates (run-level gain check,
            // stored-part gain, flow closure); the VISIT list feeds the origin, the "moved
            // nothing" check, the harvest caps and the stops. A run with no repeated dock has
            // one single-window visit per window and is unchanged.
            List<RouteVisit> visitGroups = GroupVisits(built, CollectVisitMining(tree, ordered), logMode);
            List<PerWindowManifests> allVisits = MergeVisits(built, visitGroups, logMode);

            bool midTreeDockedOrigin = ResolveMidTreeDockedOrigin(allVisits, originRec, tree, logMode);
            reject = CheckUnclosedWindows(tree, sourcePathIds, ordered,
                midTreeDockedOrigin ? VisitLastWindow(allVisits[0]).DockUT : double.NegativeInfinity, logMode);
            if (reject != null)
                return reject;

            int stopStartIndex = midTreeDockedOrigin ? 1 : 0;
            List<PerWindowManifests> visits = DropEmptyVisits(allVisits, stopStartIndex, logMode);

            // Two distinct anchors (plan D2/D3):
            //  - The SCALAR anchor (the FIRST / min-DockUT window) populates the
            //    run-level scalar result fields so every existing scalar consumer
            //    keeps compiling and a single-window run is byte-identical.
            //    (M-MIS-5 P2b: on a mid-tree docked-origin run the anchor is the
            //    first STOP - the origin window is not a stop.)
            //  - The GAIN anchor (the LAST / max-DockUT window) drives the
            //    run-level harvest gain check + flow closure: its source resolves
            //    the full lineage (deepest leg) and its dock holds the maximally-
            //    accumulated transport cargo, so an over-accumulation shows here.
            // For a single-window run first == last, so both collapse to the one
            // window and the analysis is byte-identical to pre-M4.
            PerWindowManifests anchor = visits[stopStartIndex];
            PerWindowManifests gainAnchor = built[built.Count - 1];

            // M2 gain-side flow closure (plan D6 / D3): run the gain check ONCE
            // against the GAIN anchor, with the covered-load term SUMMED across
            // every window (D3: a legit multi-pickup run whose accumulated dock
            // cargo exceeds any single window's load must not false-reject as
            // UntrackedCargoGain). Only windows from the anchor leg on count
            // (IsFromGainAnchor): an earlier stop's load is already in the anchor
            // leg's start amounts, and counting it again would hide a later gain
            // nobody witnessed. ENGAGED only when every lineage leg carries a
            // COMPLETE run manifest; otherwise LegacyFallback and the pre-M2 path
            // runs byte-identically (the summed-load is the only multi-window
            // delta, and it equals the single load for a one-window run).
            Dictionary<string, double> summedLoad = SumManifestList(built, null);
            HarvestGainCheckResult gainCheck =
                RouteHarvestAnalysis.CheckTransportGains(
                    tree, gainAnchor.Source, gainAnchor.Window, logMode,
                    anchorLeg => SumManifestList(built, anchorLeg));
            bool harvestEngaged = gainCheck.Outcome != HarvestGainOutcome.LegacyFallback;

            // Claw producer review fix 2: a skipped structural grapple window
            // that carried an unmatched transport resource gain is only
            // accountable when the run-level gain machinery is engaged (the
            // gain shows at the gain anchor's dock corner and is checked
            // against harvest windows there). On a legacy tree (incomplete /
            // BG-voided run manifests) nothing downstream can witness that
            // gain, so it fails closed - the M2 degrade posture ("run manifest
            // voided, tree degrades to legacy analysis").
            if (!harvestEngaged && unmatchedGainResource != null)
                return RejectLegacyUnmatchedGrappleGain(
                    unmatchedGainSkipped, unmatchedGainResource, logMode);

            // M1 workflow gate (design D7), run-level on the origin recording:
            // an undocked-start run carries cargo whose source was never
            // witnessed. Ordering matches pre-M4: after build, before the
            // manifest-level direction gates. Deferred on the harvest-data path.
            // (M-MIS-5 P2b) A resolved mid-tree docked origin covers the
            // un-launched cargo (the M1 depot convention), so the gate stands down.
            if (!harvestEngaged && !midTreeDockedOrigin && IsUndockedStartOrigin(originRec))
                return RejectUndockedStartOrigin(
                    built, anchor, originRec, tree, sourcePathIds, logMode);

            reject = CheckWindowDirections(allVisits, midTreeDockedOrigin, logMode);
            if (reject != null)
                return reject;

            reject = CheckStopsLeaveOrigin(visits, stopStartIndex, midTreeDockedOrigin, originRec, logMode);
            if (reject != null)
                return reject;

            // --- Run-level gain verdict (matches pre-M4 step 7) ----------------
            if (harvestEngaged && gainCheck.Outcome == HarvestGainOutcome.UntrackedGain)
                return RejectUntrackedCargoGain(gainCheck, anchor, logMode);

            // --- Run-level flow closure (plan D3; matches pre-M4 step 8) -------
            if (harvestEngaged && gainCheck.AnchorLeg?.RouteRunManifest != null)
            {
                reject = CheckFlowClosure(built, anchor, gainCheck, summedLoad, logMode);
                if (reject != null)
                    return reject;
            }

            // --- Run-level refined undocked-start gate (matches pre-M4 step 9) -
            // On the harvest-data path the deferred undocked-start verdict lands
            // here. A fully-harvest-covered delivery becomes a HARVEST-ORIGIN run
            // (D7). (M-MIS-5 P2b) A resolved mid-tree docked origin stands this
            // gate down too (modern recordings carry complete run manifests, so
            // harvestEngaged is true for them and THIS is their live gate); the
            // un-harvested delivery is covered by the depot origin debit, and the
            // run is a DOCKED-origin route, not a harvest-origin one.
            bool isHarvestOrigin = false;
            if (harvestEngaged && !midTreeDockedOrigin && IsUndockedStartOrigin(originRec))
            {
                reject = CheckHarvestRefinedUndockedStart(
                    built, anchor, visits[visits.Count - 1], gainCheck, originRec, tree, sourcePathIds, logMode);
                if (reject != null)
                    return reject;
                isHarvestOrigin = true;
            }

            List<HarvestCapEntry> harvestCaps = ResolveHarvestCaps(
                visits, stopStartIndex, harvestEngaged, isHarvestOrigin, gainCheck, originRec, logMode);

            RouteAnalysisResult eligible = BuildEligibleResult(
                visits, stopStartIndex, anchor, midTreeDockedOrigin,
                harvestEngaged, isHarvestOrigin, gainCheck, harvestCaps, logMode);
            RouteProvenanceClampResult depotDraw = ComputeDefaultDepotDraw(
                built, visits, stopStartIndex, midTreeDockedOrigin, isHarvestOrigin, harvestEngaged,
                originRec, tree, logMode);
            if (depotDraw != null)
            {
                eligible.DefaultDepotDrawManifest = depotDraw.OriginDraw;
                eligible.DefaultDepotDrawInventory = depotDraw.OriginInventoryDraw;
            }
            return eligible;
        }

        /// <summary>
        /// Per-window build (pre-M4 steps 1-2): the producer-kind gate, then
        /// BOTH transfer directions' manifests for every window in DockUT order.
        /// Returns the UnsupportedConnectionKind reject for the first window a
        /// non-admitted producer made, else null with <paramref name="built"/>
        /// holding one entry per window.
        /// </summary>
        private static RouteAnalysisResult BuildWindowManifests(
            List<WindowOnRecording> ordered,
            RouteAnalysisLogMode logMode,
            out List<PerWindowManifests> built)
        {
            built = new List<PerWindowManifests>(ordered.Count);
            for (int i = 0; i < ordered.Count; i++)
            {
                Recording source = ordered[i].Source;
                RouteConnectionWindow window = ordered[i].Window;

                // Producer kind gate (design-logistics-claw-producer.md 2.2): only
                // windows made by an admitted connection producer analyze. Capture
                // stamps Unknown for unrecognized coupling producers and the codec
                // yields Unknown for unparseable values; both name themselves here
                // instead of passing as docks. Runs BEFORE endpoint proof so the
                // reject reason is the producer, not a secondary proof gap. A None
                // kind (evidence-less window) deliberately keeps flowing to the
                // MissingEndpointProof gate, its pre-claw reject reason.
                if (IsUnsupportedConnectionKind(window.TransferKind))
                {
                    Diag(logMode,
                        $"RouteAnalysis rejected: unsupported connection kind " +
                        $"kind={window.TransferKind} source={source?.RecordingId ?? "<none>"} " +
                        $"window={window.WindowId ?? "<none>"}");
                    return new RouteAnalysisResult
                    {
                        Status = RouteAnalysisStatus.UnsupportedConnectionKind,
                        SourceRecording = source,
                        ConnectionWindow = window,
                        RejectDetail = window.TransferKind.ToString()
                    };
                }

                // The endpoint-proof gate runs AFTER the empty-grapple filter
                // (CheckEndpointProof): a proof-less STRUCTURAL grab (endpoint
                // capture failed at couple time, a warn-logged path in
                // ParsekFlight) must be skippable as a non-stop instead of
                // rejecting the whole run; dock windows always survive the
                // filter, so their proof gate is unmoved in effect.

                // M3 (plan D2/D4 item 1/6): build BOTH transfer directions up front.
                built.Add(BuildOneWindow(ordered[i], logMode));
            }
            return null;
        }

        private static PerWindowManifests BuildOneWindow(WindowOnRecording w, RouteAnalysisLogMode logMode)
        {
            string sourceId = w.Source?.RecordingId;
            return new PerWindowManifests
            {
                Source = w.Source,
                Window = w.Window,
                Resources = BuildResourceDeliveryManifest(w.Window, sourceId, logMode),
                Inventory = BuildInventoryDeliveryManifest(w.Window),
                LoadResources = BuildResourceLoadManifest(w.Window, sourceId, logMode),
                LoadInventory = BuildInventoryLoadManifest(w.Window)
            };
        }

        /// <summary>
        /// Empty-Grapple filter (design-logistics-claw-producer.md 2.2 / 4.2):
        /// a grapple window that transferred nothing in either direction is a
        /// STRUCTURAL grab (asteroid capture, derelict tug), the normal claw
        /// shape, not a workflow smell - asteroids carry no PartResources, so
        /// drill gains are witnessed by harvest windows, never window corners.
        /// Drops such windows as non-stops BEFORE the anchors are chosen, so the
        /// scalar anchor, gain anchor, summed load, and stop list all see only
        /// stop-bearing windows. Empty DOCK windows keep rejecting later
        /// (unchanged v0..M6 behavior).
        ///
        /// <para>Fail-closed pre-checks before a window may skip (review fixes
        /// 1-2): an unwitnessed transport INVENTORY gain rejects here exactly as
        /// the per-window gate would have (inventory never has harvested
        /// provenance), so the skip cannot smuggle it past; an unmatched
        /// transport RESOURCE gain (gain with no matching endpoint loss - the
        /// drilling-while-grappled shape) is noted in
        /// <paramref name="unmatchedGainResource"/> /
        /// <paramref name="unmatchedGainSkipped"/> (the FIRST such window) and
        /// the skip stays PROVISIONAL: it is only safe when the run-level gain
        /// machinery is engaged (complete run manifests), which the caller
        /// checks after the gain check; on a legacy tree it fails closed.</para>
        ///
        /// <para>If nothing stop-bearing remains, the run transferred nothing
        /// anywhere: NoDeliveryManifest with the FIRST skipped window as
        /// context. <paramref name="built"/> is replaced by the stop-bearing
        /// list only when a window was skipped.</para>
        /// </summary>
        private static RouteAnalysisResult DropEmptyGrappleWindows(
            ref List<PerWindowManifests> built,
            RouteAnalysisLogMode logMode,
            out PerWindowManifests unmatchedGainSkipped,
            out string unmatchedGainResource)
        {
            int skippedEmptyGrapple = 0;
            PerWindowManifests firstSkipped = default;
            unmatchedGainSkipped = default;
            unmatchedGainResource = null;
            var stopBearing = new List<PerWindowManifests>(built.Count);
            for (int i = 0; i < built.Count; i++)
            {
                PerWindowManifests w = built[i];
                if (w.Window.TransferKind != RouteConnectionKind.Grapple || HasAnyCargo(w))
                {
                    stopBearing.Add(w);
                    continue;
                }

                if (HasUnwitnessedInventoryGain(w.Window, out string grappleInventoryReason))
                {
                    Diag(logMode,
                        $"RouteAnalysis rejected: unwitnessed inventory gain on structural grapple window " +
                        $"source={w.Source?.RecordingId ?? "<none>"} " +
                        $"window={w.Window.WindowId ?? "<none>"} {grappleInventoryReason}");
                    return new RouteAnalysisResult
                    {
                        Status = RouteAnalysisStatus.MixedPickupDelivery,
                        SourceRecording = w.Source,
                        ConnectionWindow = w.Window
                    };
                }

                if (unmatchedGainResource == null
                    && TryFindUnmatchedTransportResourceGain(w.Window, out string gainedName))
                {
                    unmatchedGainResource = gainedName;
                    unmatchedGainSkipped = w;
                }

                skippedEmptyGrapple++;
                if (skippedEmptyGrapple == 1)
                    firstSkipped = w;
            }
            if (skippedEmptyGrapple > 0)
            {
                built = stopBearing;
                Diag(logMode,
                    $"RouteAnalysis: skipped {skippedEmptyGrapple} empty grapple window(s) as non-stops " +
                    $"(structural grabs); {built.Count} stop-bearing window(s) remain" +
                    (unmatchedGainResource != null
                        ? $"; unmatched transport gain noted resource={unmatchedGainResource}"
                        : string.Empty));
            }
            if (built.Count == 0)
            {
                Diag(logMode,
                    $"RouteAnalysis rejected: no stop-bearing window after empty-grapple skip " +
                    $"source={firstSkipped.Source?.RecordingId ?? "<none>"} " +
                    $"window={firstSkipped.Window?.WindowId ?? "<none>"}");
                return new RouteAnalysisResult
                {
                    Status = RouteAnalysisStatus.NoDeliveryManifest,
                    SourceRecording = firstSkipped.Source,
                    ConnectionWindow = firstSkipped.Window
                };
            }
            return null;
        }

        /// <summary>
        /// Endpoint-proof gate (pre-claw step 2), on the STOP-BEARING windows
        /// only: every window that is a stop must identify its endpoint; a
        /// skipped structural grab without proof is a non-stop and no longer
        /// rejects the run (review fix 3). Returns the MissingEndpointProof
        /// reject for the first proof-less window in DockUT order, else null.
        /// </summary>
        private static RouteAnalysisResult CheckEndpointProof(
            List<PerWindowManifests> built,
            RouteAnalysisLogMode logMode)
        {
            for (int i = 0; i < built.Count; i++)
            {
                PerWindowManifests w = built[i];
                if (HasEndpointProof(w.Window))
                    continue;
                Diag(logMode,
                    $"RouteAnalysis rejected: missing endpoint proof source={w.Source?.RecordingId ?? "<none>"} " +
                    $"window={w.Window.WindowId ?? "<none>"} targetPid={w.Window.TransferTargetVesselPid} " +
                    $"kind={w.Window.TransferKind} situation={w.Window.TransferEndpointSituation} " +
                    $"endpointAtDock={(w.Window.EndpointAtDock.HasValue ? "yes" : "no")}");
                return new RouteAnalysisResult
                {
                    Status = RouteAnalysisStatus.MissingEndpointProof,
                    SourceRecording = w.Source,
                    ConnectionWindow = w.Window
                };
            }
            return null;
        }

        /// <summary>
        /// (M-MIS-5 P2b) Mid-tree docked-origin ACCEPTANCE, consulted ONLY when
        /// the tree root proves neither KSC nor start-docked (every
        /// launch-rooted / start-docked-rooted run skips this entirely -
        /// byte-identity by construction). True when the run's shape is the
        /// fully SUPPORTED shuttle profile: the FIRST window becomes the run's
        /// ORIGIN, not a stop, both undocked-start gates stand down, the stops
        /// slice starts at index 1, and the scalar anchor re-points to the first
        /// STOP. Every OTHER shape falls through to the existing gates, where the
        /// P2a shuttle detector keeps rejecting the recognizable-but-unsupported
        /// family as status 9 (fail closed) and the genuine undocked start as
        /// status 6.
        ///
        /// <para>Composition with the claw producer: this runs on the FILTERED
        /// stop-bearing list, AFTER the empty-grapple filter, so an empty
        /// grapple window can never BE the resolved origin - it was dropped as a
        /// structural non-stop before the origin is chosen. That is by design:
        /// the P2b lift exists for DOCK-origin shuttles (a parked depot window),
        /// while a grapple-origin run is served by the M1 docked-start origin
        /// proof path (design-logistics-claw-producer.md 4.1), never by the
        /// window lift; IsSupportedMidTreeDockedOrigin additionally requires a
        /// DockingPort origin window so a cargo-bearing grapple window stays a
        /// STOP instead of being lifted.</para>
        /// </summary>
        private static bool ResolveMidTreeDockedOrigin(
            List<PerWindowManifests> built,
            Recording originRec,
            RecordingTree tree,
            RouteAnalysisLogMode logMode)
        {
            bool midTreeDockedOrigin = false;
            if (IsUndockedStartOrigin(originRec))
            {
                // The origin is the first VISIT: the loop starts at its LAST undock.
                var orderedWindows = new List<RouteConnectionWindow>(built.Count);
                for (int i = 0; i < built.Count; i++)
                    orderedWindows.Add(i == 0 ? VisitLastWindow(built[0]) : built[i].Window);
                midTreeDockedOrigin =
                    IsSupportedMidTreeDockedOrigin(orderedWindows, tree != null);
                if (midTreeDockedOrigin)
                {
                    RouteConnectionWindow originWindow = VisitLastWindow(built[0]);
                    Diag(logMode,
                        $"RouteAnalysis: mid-tree docked origin resolved " +
                        $"originWindowSource={VisitLastSource(built[0])?.RecordingId ?? "<none>"} " +
                        $"window={originWindow.WindowId ?? "<none>"} " +
                        $"dockUT={originWindow.DockUT.ToString("R", CultureInfo.InvariantCulture)} " +
                        $"undockUT={originWindow.UndockUT.ToString("R", CultureInfo.InvariantCulture)} " +
                        $"stops={built.Count - 1}" +
                        (built[0].Members != null
                            ? $" originDocks={built[0].Members.Count.ToString(CultureInfo.InvariantCulture)}"
                            : string.Empty));
                }
            }
            return midTreeDockedOrigin;
        }

        /// <summary>
        /// The legacy-tree reject for a skipped structural grapple window that
        /// carried an unmatched transport resource gain (claw producer review
        /// fix 2): UntrackedCargoGain naming the first such window and resource.
        /// </summary>
        private static RouteAnalysisResult RejectLegacyUnmatchedGrappleGain(
            PerWindowManifests unmatchedGainSkipped,
            string unmatchedGainResource,
            RouteAnalysisLogMode logMode)
        {
            Diag(logMode,
                $"RouteAnalysis rejected: unmatched transport gain in skipped grapple window on legacy tree " +
                $"resource={unmatchedGainResource} " +
                $"source={unmatchedGainSkipped.Source?.RecordingId ?? "<none>"} " +
                $"window={unmatchedGainSkipped.Window?.WindowId ?? "<none>"}");
            return new RouteAnalysisResult
            {
                Status = RouteAnalysisStatus.UntrackedCargoGain,
                SourceRecording = unmatchedGainSkipped.Source,
                ConnectionWindow = unmatchedGainSkipped.Window,
                RejectDetail = unmatchedGainResource +
                    ": gained across a structural grapple window with no complete run manifest to witness it"
            };
        }

        /// <summary>
        /// The non-harvest undocked-start reject (M1 workflow gate, design D7).
        /// M-MIS-5 P2a (verdict C6, site 1 of 2): the recognizable shuttle shape
        /// gets its own honest status (MidRecordingStartTrimUnsupported) instead
        /// of the generic UndockedStartOrigin. A reject stays a reject.
        /// </summary>
        private static RouteAnalysisResult RejectUndockedStartOrigin(
            List<PerWindowManifests> built,
            PerWindowManifests anchor,
            Recording originRec,
            RecordingTree tree,
            HashSet<string> sourcePathIds,
            RouteAnalysisLogMode logMode)
        {
            StartTrimShuttleDetection shuttle =
                DetectStartTrimShuttleAtGate(built, tree, sourcePathIds, originRec);
            if (shuttle.IsShuttleFamily)
            {
                Diag(logMode,
                    $"RouteAnalysis rejected: mid-recording start-trim unsupported (shuttle family) " +
                    $"originRec={originRec?.RecordingId ?? "<none>"} signal={shuttle.Signal} " +
                    $"originDockUT={shuttle.OriginDockUT.ToString("R", CultureInfo.InvariantCulture)} " +
                    $"windows={built.Count}");
                return BuildStartTrimShuttleReject(shuttle, anchor);
            }

            Diag(logMode,
                $"RouteAnalysis rejected: undocked-start origin originRec={originRec?.RecordingId ?? "<none>"} " +
                $"launchSite={(string.IsNullOrEmpty(originRec?.LaunchSiteName) ? "<none>" : originRec.LaunchSiteName)} " +
                $"startBody={(string.IsNullOrEmpty(originRec?.StartBodyName) ? "<none>" : originRec.StartBodyName)} " +
                $"originProof={(HasDockedOriginProof(originRec) ? "yes" : "no")} " +
                $"selfOriginProof={(IsSelfOriginProof(originRec?.RouteOriginProof) ? "yes" : "no")}");
            return new RouteAnalysisResult
            {
                Status = RouteAnalysisStatus.UndockedStartOrigin,
                SourceRecording = anchor.Source,
                ConnectionWindow = anchor.Window
            };
        }

        /// <summary>
        /// Per-window direction gates (pre-M4 steps 5-6), run per window in
        /// DockUT order: inventory closure is WINDOW-LOCAL (OQ3), and the
        /// no-delivery-AND-no-load gate is per window (an empty window is not a
        /// stop). Returns the first window's reject, else null.
        /// </summary>
        private static RouteAnalysisResult CheckWindowDirections(
            List<PerWindowManifests> built,
            bool midTreeDockedOrigin,
            RouteAnalysisLogMode logMode)
        {
            for (int i = 0; i < built.Count; i++)
            {
                PerWindowManifests visit = built[i];
                int memberCount = visit.Members?.Count ?? 1;
                for (int m = 0; m < memberCount; m++)
                {
                    PerWindowManifests w = visit.Members != null ? visit.Members[m] : visit;

                    // M3 direction classification (plan D2/D7): an unwitnessed
                    // transport inventory gain (gain with no matching endpoint loss)
                    // fails closed window-locally - stored cargo has no harvested
                    // provenance, so it can never be admitted as a load term. Matching
                    // is by KIND key (2026-09-02 ruling), so a part stock re-serialized
                    // in transit no longer reads as a gain out of nowhere.
                    if (HasUnwitnessedInventoryGain(w.Window, out string inventoryPickupReason))
                    {
                        // Info, NOT Diag: a silent refusal here cost the operator a
                        // whole hand-flown session (the Diag below is log-mode-gated
                        // and was absent from that KSP.log). Rate-limited because the
                        // Logistics window re-analyses at about 1 Hz while it is open
                        // and a refusal is a STANDING condition; the key carries the
                        // window AND the reason, so a CHANGED reason prints at once.
                        ParsekLog.InfoRateLimited("Route",
                            $"unwitnessed-inventory|{w.Window.WindowId ?? "<none>"}|{inventoryPickupReason}",
                            $"RouteAnalysis reject reason: unwitnessed inventory gain " +
                            $"source={w.Source?.RecordingId ?? "<none>"} " +
                            $"window={w.Window.WindowId ?? "<none>"} {inventoryPickupReason}",
                            60.0);
                        Diag(logMode,
                            $"RouteAnalysis rejected: unwitnessed inventory gain " +
                            $"source={w.Source?.RecordingId ?? "<none>"} " +
                            $"window={w.Window.WindowId ?? "<none>"} {inventoryPickupReason}");
                        return new RouteAnalysisResult
                        {
                            Status = RouteAnalysisStatus.MixedPickupDelivery,
                            SourceRecording = w.Source,
                            ConnectionWindow = w.Window
                        };
                    }
                }

                // Gate fix (a) (plan D4): reject only when NO cargo flowed in
                // EITHER direction at this window (a window that transferred
                // nothing is not a stop). Same predicate as the empty-grapple
                // filter (HasAnyCargo) so the two gates cannot diverge.
                // (M-MIS-5 P2b) The resolved ORIGIN window is exempt: it is not
                // a stop, and a parked origin window (docked with no transfer)
                // is legitimate - it mirrors the M1 start-docked shape, where no
                // window exists at all. The exemption and the empty-grapple
                // filter never contend: an empty grapple window was dropped
                // before origin resolution, so the exempted window here is
                // always a DOCK window.
                // A visit (todo A7) is judged by its net cargo; an empty visit at another
                // vessel was marked a non-stop when another stop remains.
                if (midTreeDockedOrigin && i == 0)
                    continue;
                if (visit.NonStop)
                    continue;
                if (!HasAnyCargo(visit))
                {
                    Diag(logMode,
                        $"RouteAnalysis rejected: no delivery or load manifest source={visit.Source?.RecordingId ?? "<none>"} " +
                        $"window={visit.Window.WindowId ?? "<none>"}");
                    return new RouteAnalysisResult
                    {
                        Status = RouteAnalysisStatus.NoDeliveryManifest,
                        SourceRecording = visit.Source,
                        ConnectionWindow = visit.Window
                    };
                }
            }
            return null;
        }

        /// <summary>
        /// The run-level gain verdict (pre-M4 step 7): the gain check found a
        /// transport gain no harvest window covers.
        /// </summary>
        private static RouteAnalysisResult RejectUntrackedCargoGain(
            HarvestGainCheckResult gainCheck,
            PerWindowManifests anchor,
            RouteAnalysisLogMode logMode)
        {
            Diag(logMode,
                $"RouteAnalysis rejected: untracked cargo gain resource={gainCheck.RejectResource} " +
                $"gained={gainCheck.RejectGained.ToString("R", CultureInfo.InvariantCulture)} " +
                $"harvested={gainCheck.RejectHarvested.ToString("R", CultureInfo.InvariantCulture)} " +
                $"source={anchor.Source?.RecordingId ?? "<none>"}");
            return new RouteAnalysisResult
            {
                Status = RouteAnalysisStatus.UntrackedCargoGain,
                SourceRecording = anchor.Source,
                ConnectionWindow = anchor.Window,
                RejectDetail = gainCheck.RejectDetail,
                HarvestedManifest = gainCheck.HarvestedManifest,
                FirstHarvestWindow = gainCheck.FirstHarvestWindow
            };
        }

        /// <summary>
        /// Run-level flow closure (plan D3; pre-M4 step 8). Feeds
        /// ComputeFlowClosure the FULL per-window lists: launched = the anchor
        /// leg's StartTransportResources; loaded / delivered sum over every
        /// window from that leg on (<see cref="IsFromGainAnchor"/>: what an earlier
        /// stop gave or took is already in the leg's start amounts, so a flight with
        /// one leg per hop closes over its last hop); residual = the LAST (max-DockUT) window's
        /// UndockTransportResources (run-end transport state - a SUM would
        /// double-count cargo still aboard). For one window this is exactly the
        /// pre-M4 length-1 call. Returns the FlowDoesNotClose reject, else null.
        /// The caller runs it only when the gain check engaged and resolved an
        /// anchor leg with a run manifest.
        /// </summary>
        private static RouteAnalysisResult CheckFlowClosure(
            List<PerWindowManifests> built,
            PerWindowManifests anchor,
            HarvestGainCheckResult gainCheck,
            Dictionary<string, double> summedLoad,
            RouteAnalysisLogMode logMode)
        {
            var loadedWindows = new List<Dictionary<string, double>>(built.Count);
            var deliveredWindows = new List<Dictionary<string, double>>(built.Count);
            for (int i = 0; i < built.Count; i++)
            {
                if (!IsFromGainAnchor(built[i], gainCheck.AnchorLeg))
                    continue;
                loadedWindows.Add(built[i].LoadResources);
                deliveredWindows.Add(built[i].Resources);
            }
            Dictionary<string, double> residual =
                ToAmountDict(built[built.Count - 1].Window.UndockTransportResources);

            FlowClosureResult closure = ComputeFlowClosure(
                ToAmountDict(gainCheck.AnchorLeg.RouteRunManifest.StartTransportResources),
                loadedWindows,
                gainCheck.HarvestedManifest,
                deliveredWindows,
                residual,
                gainCheck.HarvestEdgeSlack);
            if (closure.Closes)
                return null;

            Diag(logMode,
                $"RouteAnalysis rejected: flow does not close resource={closure.OffendingResource} " +
                $"unaccounted={closure.UnaccountedQuantity.ToString("R", CultureInfo.InvariantCulture)} " +
                $"source={anchor.Source?.RecordingId ?? "<none>"}");
            return new RouteAnalysisResult
            {
                Status = RouteAnalysisStatus.FlowDoesNotClose,
                SourceRecording = anchor.Source,
                ConnectionWindow = anchor.Window,
                RejectDetail = closure.RejectDetail,
                ResourceLoadManifest = (summedLoad != null && summedLoad.Count > 0)
                    ? summedLoad
                    : null,
                HarvestedManifest = gainCheck.HarvestedManifest,
                FirstHarvestWindow = gainCheck.FirstHarvestWindow
            };
        }

        /// <summary>
        /// The harvest-refined undocked-start gate (pre-M4 step 9), run only on
        /// the harvest-data path for an undocked-start run with no resolved
        /// mid-tree origin. Returns the reject (UndockedStartOrigin, or status 9
        /// for the recognizable shuttle family) when the delivery is not fully
        /// covered by witnessed harvest; returns null, after logging the
        /// harvest-origin verdict, when it is (the run is a HARVEST-ORIGIN run,
        /// D7).
        /// </summary>
        private static RouteAnalysisResult CheckHarvestRefinedUndockedStart(
            List<PerWindowManifests> built,
            PerWindowManifests anchor,
            PerWindowManifests gainAnchor,
            HarvestGainCheckResult gainCheck,
            Recording originRec,
            RecordingTree tree,
            HashSet<string> sourcePathIds,
            RouteAnalysisLogMode logMode)
        {
            string undockedRejectReason = FindUnharvestedDeliveryReason(gainAnchor, gainCheck);
            if (undockedRejectReason != null)
            {
                // M-MIS-5 P2a (verdict C6, site 2 of 2): same shuttle
                // classification on the harvest-refined reject - a depot
                // pickup covering the delivery is a LOAD, not a harvest, so
                // the recorded shuttle lands exactly here. The status-9
                // result mirrors the status-6 result's harvest fields.
                StartTrimShuttleDetection shuttle =
                    DetectStartTrimShuttleAtGate(built, tree, sourcePathIds, originRec);
                if (shuttle.IsShuttleFamily)
                {
                    Diag(logMode,
                        $"RouteAnalysis rejected: mid-recording start-trim unsupported (shuttle family, harvest-refined) " +
                        $"originRec={originRec?.RecordingId ?? "<none>"} signal={shuttle.Signal} " +
                        $"originDockUT={shuttle.OriginDockUT.ToString("R", CultureInfo.InvariantCulture)} " +
                        $"windows={built.Count} reason={undockedRejectReason}");
                    RouteAnalysisResult shuttleReject =
                        BuildStartTrimShuttleReject(shuttle, anchor);
                    shuttleReject.HarvestedManifest = gainCheck.HarvestedManifest;
                    shuttleReject.FirstHarvestWindow = gainCheck.FirstHarvestWindow;
                    return shuttleReject;
                }

                Diag(logMode,
                    $"RouteAnalysis rejected: undocked-start origin (harvest-refined) " +
                    $"originRec={originRec?.RecordingId ?? "<none>"} reason={undockedRejectReason}");
                return new RouteAnalysisResult
                {
                    Status = RouteAnalysisStatus.UndockedStartOrigin,
                    SourceRecording = anchor.Source,
                    ConnectionWindow = anchor.Window,
                    HarvestedManifest = gainCheck.HarvestedManifest,
                    FirstHarvestWindow = gainCheck.FirstHarvestWindow
                };
            }

            Diag(logMode,
                $"RouteAnalysis: undocked start fully harvest-covered -> harvest origin " +
                $"originRec={originRec?.RecordingId ?? "<none>"} " +
                $"resources={anchor.Resources?.Count ?? 0}");
            return null;
        }

        /// <summary>
        /// Why the gain-anchor (last) window's delivery is NOT fully covered by
        /// witnessed harvest, or null when it is: any inventory delivery (stored
        /// parts are never harvestable), else the FIRST resource, in delivery
        /// manifest order, whose delivered amount exceeds the harvested amount
        /// plus <see cref="RouteHarvestAnalysis.GainEpsilon"/> and the per-resource
        /// edge slack. Checked against the gain anchor, consistent with the gain
        /// measurement; for one window this is the one window. A multi-stop
        /// harvest-origin run checking EVERY delivery is beyond A1's scope (A1
        /// multi-stop is KSC-origin delivery, which never reaches this gate).
        /// </summary>
        private static string FindUnharvestedDeliveryReason(
            PerWindowManifests gainAnchor,
            HarvestGainCheckResult gainCheck)
        {
            string undockedRejectReason = null;
            if (gainAnchor.Inventory != null && gainAnchor.Inventory.Count > 0)
            {
                undockedRejectReason = "inventory-delivery-not-harvestable";
            }
            else if (gainAnchor.Resources != null)
            {
                foreach (KeyValuePair<string, double> kvp in gainAnchor.Resources)
                {
                    double harvestedAmount = 0.0;
                    gainCheck.HarvestedManifest?.TryGetValue(kvp.Key, out harvestedAmount);
                    // HARVEST-WINDOW-EDGE-FRAME: the same verdict-only edge
                    // slack as the gain check; the delivery clamp still lowers
                    // the credited amount to the plausible harvest.
                    double edgeSlack = 0.0;
                    gainCheck.HarvestEdgeSlack?.TryGetValue(kvp.Key, out edgeSlack);
                    if (kvp.Value > harvestedAmount + RouteHarvestAnalysis.GainEpsilon + edgeSlack)
                    {
                        undockedRejectReason =
                            $"delivered-exceeds-harvested resource={kvp.Key} " +
                            $"delivered={kvp.Value.ToString("R", CultureInfo.InvariantCulture)} " +
                            $"harvested={harvestedAmount.ToString("R", CultureInfo.InvariantCulture)}";
                        break;
                    }
                }
            }
            return undockedRejectReason ?? FindUnharvestedConvertedInputReason(gainAnchor, gainCheck);
        }

        /// <summary>
        /// Why the converters' input is NOT covered by witnessed harvest, or null when
        /// it is (owner ruling 2026-12-19, "Charge the converted input"): a harvest
        /// origin has no depot to charge the input to, so per resource the harvest
        /// must cover the delivery AND the input the converters used
        /// (<see cref="HarvestGainCheckResult.ConvertedInputManifest"/>), else the run
        /// made route cargo from cargo it did not mine (a refinery fed from Ore that
        /// was aboard before the run). Witnessed figures and the same edge slack as the
        /// delivery check; the first resource in ordinal order. Pure.
        /// </summary>
        private static string FindUnharvestedConvertedInputReason(
            PerWindowManifests gainAnchor,
            HarvestGainCheckResult gainCheck)
        {
            Dictionary<string, double> converted = gainCheck?.ConvertedInputManifest;
            if (converted == null || converted.Count == 0)
                return null;
            var names = new List<string>(converted.Keys);
            names.Sort(StringComparer.Ordinal);
            for (int i = 0; i < names.Count; i++)
            {
                string name = names[i];
                double used = converted[name];
                if (!(used > RouteHarvestAnalysis.GainEpsilon))
                    continue;
                double delivered = 0.0;
                gainAnchor.Resources?.TryGetValue(name, out delivered);
                double harvestedAmount = 0.0;
                gainCheck.HarvestedManifest?.TryGetValue(name, out harvestedAmount);
                double edgeSlack = 0.0;
                gainCheck.HarvestEdgeSlack?.TryGetValue(name, out edgeSlack);
                if (used + delivered > harvestedAmount + RouteHarvestAnalysis.GainEpsilon + edgeSlack)
                    return $"converted-input-not-harvested resource={name} " +
                        $"converted={used.ToString("R", CultureInfo.InvariantCulture)} " +
                        $"delivered={delivered.ToString("R", CultureInfo.InvariantCulture)} " +
                        $"harvested={harvestedAmount.ToString("R", CultureInfo.InvariantCulture)}";
            }
            return null;
        }

        /// <summary>
        /// The harvest caps an Eligible result reports: the gain check's own
        /// list on the harvest-data path, null on the legacy path; on a
        /// HARVEST-ORIGIN run (HARVEST-ROUTE-PLAUSIBILITY-CAP, owner ruling
        /// 2026-10-06) the caps the plausibility clamp applied. A harvest-origin
        /// route delivers its harvest every run, so each delivery is limited to
        /// what the drills could plausibly produce in the recorded time. The
        /// stops share one budget in stop order; the dictionaries are this
        /// analysis' own (BuildResourceDeliveryManifest), so the clamp is in
        /// place and the anchor scalar sees it through the shared reference.
        /// </summary>
        private static List<HarvestCapEntry> ResolveHarvestCaps(
            List<PerWindowManifests> built,
            int stopStartIndex,
            bool harvestEngaged,
            bool isHarvestOrigin,
            HarvestGainCheckResult gainCheck,
            Recording originRec,
            RouteAnalysisLogMode logMode)
        {
            List<HarvestCapEntry> harvestCaps = harvestEngaged ? gainCheck.HarvestCaps : null;
            if (isHarvestOrigin)
            {
                var deliveries = new List<Dictionary<string, double>>(built.Count - stopStartIndex);
                for (int i = stopStartIndex; i < built.Count; i++)
                    deliveries.Add(built[i].Resources);
                harvestCaps = RouteHarvestAnalysis.ClampDeliveriesToPlausibleHarvest(
                    deliveries, gainCheck.PlausibleHarvestedManifest, gainCheck.HarvestEdgeSlack);
                if (harvestCaps.Count > 0)
                    Diag(logMode,
                        $"RouteAnalysis: harvest-origin delivery capped to plausible harvest " +
                        $"originRec={originRec?.RecordingId ?? "<none>"} " +
                        $"{RouteHarvestAnalysis.FormatCapsForLog(harvestCaps)}");
            }
            return harvestCaps;
        }

        /// <summary>
        /// The Eligible result: the per-stop collection plus the anchor scalars.
        /// Backing-mission render geometry keys on UndockUT, so a non-finite
        /// anchor UndockUT is warned about in Diagnostic mode (RouteBuilder
        /// independently rejects it).
        /// </summary>
        private static RouteAnalysisResult BuildEligibleResult(
            List<PerWindowManifests> built,
            int stopStartIndex,
            PerWindowManifests anchor,
            bool midTreeDockedOrigin,
            bool harvestEngaged,
            bool isHarvestOrigin,
            HarvestGainCheckResult gainCheck,
            List<HarvestCapEntry> harvestCaps,
            RouteAnalysisLogMode logMode)
        {
            if (logMode == RouteAnalysisLogMode.Diagnostic &&
                (double.IsNaN(anchor.Window.UndockUT) || double.IsInfinity(anchor.Window.UndockUT)))
                ParsekLog.Warn("Route",
                    $"RouteAnalysis: eligible window carries non-finite UndockUT source={anchor.Source?.RecordingId ?? "<none>"} " +
                    $"window={anchor.Window.WindowId ?? "<none>"} undockUT={anchor.Window.UndockUT.ToString("R", CultureInfo.InvariantCulture)} " +
                    "(RouteBackingMission cannot derive the [launch..undock] trim; RouteBuilder will reject)");

            List<RouteAnalysisStop> stops = BuildStops(built, stopStartIndex);

            Diag(logMode,
                $"RouteAnalysis eligible: source={anchor.Source?.RecordingId ?? "<none>"} " +
                $"window={anchor.Window.WindowId ?? "<none>"} stops={stops.Count} " +
                $"resources={anchor.Resources?.Count ?? 0} " +
                $"load={anchor.LoadResources?.Count ?? 0} " +
                $"inventory={anchor.Inventory?.Count ?? 0} " +
                $"inventoryLoad={anchor.LoadInventory?.Count ?? 0} " +
                $"harvestData={(harvestEngaged ? "1" : "0")} " +
                $"harvestOrigin={(isHarvestOrigin ? "1" : "0")} " +
                $"midTreeOrigin={(midTreeDockedOrigin ? "1" : "0")}");

            bool anchorHasInventoryLoad = anchor.LoadInventory != null && anchor.LoadInventory.Count > 0;
            return new RouteAnalysisResult
            {
                Status = RouteAnalysisStatus.Eligible,
                // Scalar fields mirror the ANCHOR stop so every existing scalar
                // consumer (RouteBuilder, formatters, candidate finder, UI) keeps
                // compiling and a single-window run is byte-identical. Consuming
                // the Stops list to build N stops is Phase A2.
                SourceRecording = anchor.Source,
                ConnectionWindow = anchor.Window,
                ResourceDeliveryManifest = anchor.Resources,
                InventoryDeliveryManifest = anchor.Inventory,
                ResourceLoadManifest = (anchor.LoadResources != null && anchor.LoadResources.Count > 0)
                    ? anchor.LoadResources
                    : null,
                InventoryLoadManifest = anchorHasInventoryLoad ? anchor.LoadInventory : null,
                HarvestedManifest = harvestEngaged ? gainCheck.HarvestedManifest : null,
                PlausibleHarvestedManifest = harvestEngaged ? gainCheck.PlausibleHarvestedManifest : null,
                HarvestEdgeSlack = harvestEngaged ? gainCheck.HarvestEdgeSlack : null,
                ConvertedInputManifest = harvestEngaged ? gainCheck.PlausibleConvertedInputManifest : null,
                HarvestCaps = harvestCaps,
                IsHarvestOrigin = isHarvestOrigin,
                FirstHarvestWindow = harvestEngaged ? gainCheck.FirstHarvestWindow : null,
                Stops = stops,
                IsMidTreeDockedOrigin = midTreeDockedOrigin,
                OriginConnectionWindow = midTreeDockedOrigin ? VisitLastWindow(built[0]) : null,
                OriginSourceRecording = midTreeDockedOrigin ? VisitLastSource(built[0]) : null,
                OriginVisitWindows = midTreeDockedOrigin ? VisitWindows(built[0]) : null
            };
        }

        /// <summary>
        /// One <see cref="RouteAnalysisStop"/> per stop window in DockUT order.
        /// (M-MIS-5 P2b) On a mid-tree docked-origin run the ORIGIN window
        /// (index 0) is not a stop - the slice starts at
        /// <paramref name="stopStartIndex"/>. An empty load manifest is
        /// reported as null.
        /// </summary>
        private static List<RouteAnalysisStop> BuildStops(
            List<PerWindowManifests> built,
            int stopStartIndex)
        {
            var stops = new List<RouteAnalysisStop>(built.Count - stopStartIndex);
            for (int i = stopStartIndex; i < built.Count; i++)
            {
                PerWindowManifests w = built[i];
                bool wHasInventoryLoad = w.LoadInventory != null && w.LoadInventory.Count > 0;
                stops.Add(new RouteAnalysisStop
                {
                    ConnectionWindow = w.Window,
                    ResourceDeliveryManifest = w.Resources,
                    InventoryDeliveryManifest = w.Inventory,
                    ResourceLoadManifest = (w.LoadResources != null && w.LoadResources.Count > 0)
                        ? w.LoadResources
                        : null,
                    InventoryLoadManifest = wHasInventoryLoad ? w.LoadInventory : null,
                    EndpointAtDock = w.Window.EndpointAtDock ?? default(RouteEndpoint),
                    DockUT = w.Window.DockUT,
                    SourceRecording = w.Source,
                    MemberWindows = VisitWindows(w),
                    MemberSources = VisitSources(w)
                });
            }
            return stops;
        }

        /// <summary>
        /// (M-MIS-5 P2b) Acceptance predicate for the SUPPORTED mid-tree
        /// docked-origin (shuttle) shape, consulted only when the tree root
        /// proves neither a KSC launch nor a start-docked origin: at least two
        /// completed windows, a committed tree (the start trim derives from tree
        /// composition), and a first window that is a DOCK window (claw-producer
        /// composition: a grapple window is never lifted as an origin - a
        /// cargo-bearing grapple window is a STOP, and a run that genuinely
        /// starts grappled is served by the M1 docked-start origin proof,
        /// design-logistics-claw-producer.md 4.1) whose UndockUT is finite, not
        /// before its own DockUT, endpoint-proven, and STRICTLY before the next
        /// window's dock (so every stop's dock phase lies inside the lifted span
        /// and the loop clock can fire it). Pure. A false here does NOT reject
        /// by itself - the run falls through to the undocked-start gates, where
        /// the P2a <see cref="ClassifyStartTrimShuttle"/> detector routes the
        /// recognizable-but-unsupported family to status 9 and everything else
        /// to the existing rejects (fail closed).
        /// </summary>
        internal static bool IsSupportedMidTreeDockedOrigin(
            List<RouteConnectionWindow> orderedWindows, bool hasTree)
        {
            if (!hasTree || orderedWindows == null || orderedWindows.Count < 2)
                return false;

            RouteConnectionWindow originWindow = orderedWindows[0];
            if (originWindow == null || orderedWindows[1] == null)
                return false;
            // Claw-producer composition: the P2b lift is a DOCK-origin shape.
            // A grapple window reaching index 0 is cargo-bearing (an empty one
            // was already dropped as a structural non-stop) and stays a STOP.
            if (originWindow.TransferKind != RouteConnectionKind.DockingPort)
                return false;
            if (double.IsNaN(originWindow.UndockUT) || double.IsInfinity(originWindow.UndockUT)
                || originWindow.UndockUT < originWindow.DockUT)
                return false;
            // Defensive: the per-window endpoint-proof gate has already rejected
            // proof-less windows before this predicate runs in production.
            if (!HasEndpointProof(originWindow))
                return false;
            return originWindow.UndockUT < orderedWindows[1].DockUT;
        }

        /// <summary>
        /// True when <paramref name="window"/>'s cargo moved at or after the start of
        /// <paramref name="anchorLeg"/>, the leg the run-level gain check and flow closure
        /// measure from. Judged by dock time, or by the leg carrying the window itself (a
        /// held leg's first sample can come a frame after its grab). True for a dock with no
        /// time, which only a single-window run can have.
        /// </summary>
        private static bool IsFromGainAnchor(PerWindowManifests window, Recording anchorLeg)
        {
            return anchorLeg == null
                || ReferenceEquals(window.Source, anchorLeg)
                || !(window.Window.DockUT < anchorLeg.StartUT);
        }

        /// <summary>
        /// M4a (plan D3): sums the resource LOAD manifests of the windows from
        /// <paramref name="anchorLeg"/> on (null: every window) into one
        /// dict, so the run-level harvest "covered" term credits every witnessed
        /// pickup it measures over. Null/empty manifests
        /// are skipped; returns null when no window loads anything (so the harvest
        /// check sees the same null a delivery-only run passed pre-M4).
        /// </summary>
        private static Dictionary<string, double> SumManifestList(
            List<PerWindowManifests> built, Recording anchorLeg)
        {
            Dictionary<string, double> summed = null;
            for (int i = 0; i < built.Count; i++)
            {
                Dictionary<string, double> load = built[i].LoadResources;
                if (load == null || load.Count == 0 || !IsFromGainAnchor(built[i], anchorLeg))
                    continue;
                if (summed == null)
                    summed = new Dictionary<string, double>(StringComparer.Ordinal);
                foreach (KeyValuePair<string, double> kvp in load)
                {
                    summed.TryGetValue(kvp.Key, out double existing);
                    summed[kvp.Key] = existing + kvp.Value;
                }
            }
            return summed;
        }

        private static RouteAnalysisResult MissingProof(RouteAnalysisLogMode logMode)
        {
            Diag(logMode, "RouteAnalysis rejected: missing route proof");
            return new RouteAnalysisResult { Status = RouteAnalysisStatus.MissingRouteProof };
        }

        // Per-call INFO diagnostic, emitted only in Diagnostic mode. In Quiet mode
        // (the ~1/second candidate sweep) the per-tree lines are suppressed; the
        // sweep's single batch summary (RouteCandidateFinder) carries the aggregate.
        private static void Diag(RouteAnalysisLogMode logMode, string message)
        {
            if (logMode == RouteAnalysisLogMode.Diagnostic)
                ParsekLog.Info("Route", message);
        }

        /// <summary>
        /// True when the origin recording proves a KSC-class origin, a free source of cargo:
        /// launched from a named launch site, on the home world or on another body where a mod put
        /// one (owner ruling 2026-12-16). Off the home world a name known to stand on another body
        /// is a leftover of an earlier launch and proves nothing
        /// (<see cref="LaunchSiteRegistry.IsLaunchSiteStart"/>). Shared with
        /// <c>RouteBuilder.TryResolveRouteOrigin</c> and
        /// <see cref="RouteCreationFormatters.ResolveOriginIdentity"/> so the
        /// analysis gate, the builder and the display classification cannot diverge.
        /// </summary>
        internal static bool IsKscOriginRecording(Recording originRec)
        {
            return originRec != null
                && LaunchSiteRegistry.IsLaunchSiteStart(originRec.LaunchSiteName, originRec.StartBodyName);
        }

        /// <summary>
        /// True when the origin recording carries a BOUND and PICKUP-VALIDATED start-docked
        /// origin proof. Three conditions, each rejecting a different unproven shape (P12):
        ///
        /// <list type="number">
        /// <item>the proof exists at all;</item>
        /// <item><c>BindState == BoundAtUndock</c> - an undock actually separated the captured
        /// pair, so one half is the origin and the other is the transport. A proof still
        /// <c>PairPendingBinding</c>, or <c>UnboundAtStop</c> (the recording ended while still
        /// docked), names NO origin: nothing witnessed which half the run left behind. A
        /// pre-P12 persisted proof also lands here, because its bind state deserializes to the
        /// 0 default;</item>
        /// <item><c>PickupValidated</c> - the transport's own manifests witnessed the cargo
        /// coming aboard, or at minimum leaving the seam aboard the transport (design 19.2.2
        /// item 2, the "Loaded" provenance). A run that picked nothing up at the origin is not
        /// supplied by it.</item>
        /// </list>
        ///
        /// <para>The identity is then the origin half's ROOT PART UID (a launch-unique part
        /// flightID). The vessel pid is a corroborating key stamped at the bind behind the
        /// launch-guid gate and may legitimately still be 0, so it is NOT part of the gate.</para>
        ///
        /// <para>Shared with <see cref="RouteCreationFormatters.ResolveOriginIdentity"/> and
        /// <c>RouteBuilder.TryResolveRouteOrigin</c>.</para>
        /// </summary>
        internal static bool HasDockedOriginProof(Recording originRec)
        {
            RouteOriginProof proof = originRec?.RouteOriginProof;
            return proof != null
                && proof.StartDockedOriginBindState == StartDockedOriginBindState.BoundAtUndock
                && proof.StartDockedOriginPickupValidated
                && proof.StartDockedOriginRootPartUId != 0
                && !IsSelfOriginProof(proof);
        }

        /// <summary>
        /// READ-SIDE REFUSAL of a proof that names the TRANSPORT as its own supply origin.
        /// Both roots are launch-unique part flightIDs, so equality here is not a craft-baked
        /// persistentId coincidence - it is one vessel on both sides of the seam.
        ///
        /// <para>WHY IT EXISTS EVEN THOUGH THE BINDER NEVER WRITES ONE. The binder stamps the two
        /// roots from the two DIFFERENT halves of one seam, so a self-origin cannot come out of
        /// it, and the operator's 2026-09-03 relay save does not carry one either: its hop-1
        /// proof is INVERTED (<c>originRoot=3466447829</c> rover C, <c>transportRoot=549109006</c>
        /// rover B) and is refused by <c>pickupValidated=0</c>, which the oracle
        /// <c>RoverRelayCOracleTests</c> pins. This guard is the read-side floor under that:
        /// recordings are never migrated - the schema contract is one current format - so a
        /// proof written by any earlier or foreign producer stays on disk as written and has
        /// to be refused at the READ, not only at the write. A self-origin proof cannot be
        /// repaired here either: nothing in it says which half was actually the depot. It
        /// simply is not a proof, and a run
        /// that needs one falls to <see cref="RouteAnalysisStatus.UndockedStartOrigin"/>
        /// exactly as if the bind had never happened - which under the operator ruling is the
        /// honest answer, since no vessel is ever its own origin.</para>
        /// </summary>
        internal static bool IsSelfOriginProof(RouteOriginProof proof)
        {
            return proof != null
                && proof.StartDockedOriginRootPartUId != 0
                && proof.StartDockedOriginRootPartUId == proof.StartDockedTransportRootPartUId;
        }

        /// <summary>
        /// M1 workflow gate (design D7): true when the origin recording proves
        /// NEITHER a KSC launch NOR a start-docked origin partner, i.e. the run
        /// started undocked with cargo already aboard so the cargo's source was
        /// never witnessed. A null recording counts as undocked (no proof can be
        /// verified).
        /// </summary>
        internal static bool IsUndockedStartOrigin(Recording originRec)
        {
            return !IsKscOriginRecording(originRec) && !HasDockedOriginProof(originRec);
        }

        /// <summary>
        /// True when the window moved ANY admitted cargo in either direction
        /// (resources or inventory, delivery or load). The single stop-vs-non-stop
        /// predicate shared by the empty-grapple filter and the per-window
        /// no-delivery-AND-no-load gate so the two can never diverge.
        /// </summary>
        private static bool HasAnyCargo(PerWindowManifests w)
        {
            return (w.Resources != null && w.Resources.Count > 0)
                || (w.Inventory != null && w.Inventory.Count > 0)
                || (w.LoadResources != null && w.LoadResources.Count > 0)
                || (w.LoadInventory != null && w.LoadInventory.Count > 0);
        }

        /// <summary>
        /// Claw producer review fix 2: detects a routable transport-side
        /// resource GAIN across the window with no matching endpoint loss
        /// (transportGain above epsilon while endpointLoss is not) - the shape
        /// the load manifest deliberately refuses to admit. Uses the same
        /// admission-direction exclusions as the manifest builders (EC /
        /// IntakeAir and undefined names never trip it; they cannot route
        /// anywhere downstream either). The drilling-while-grappled window is
        /// the legitimate instance: its gain is witnessed by harvest windows
        /// at run level, so callers must treat a hit as "needs the engaged
        /// gain machinery", not as an immediate reject.
        /// </summary>
        internal static bool TryFindUnmatchedTransportResourceGain(
            RouteConnectionWindow window, out string resourceName)
        {
            resourceName = null;
            var names = new Dictionary<string, double>();
            AddResourceDeliveryKeys(names, window.DockEndpointResources);
            AddResourceDeliveryKeys(names, window.UndockEndpointResources);
            AddResourceDeliveryKeys(names, window.DockTransportResources);
            AddResourceDeliveryKeys(names, window.UndockTransportResources);

            foreach (KeyValuePair<string, double> kvp in names)
            {
                string name = kvp.Key;
                if (!ResourceTransferability.IsRoutableResource(name, out _))
                    continue;

                double transportGain =
                    GetResourceAmount(window.UndockTransportResources, name) -
                    GetResourceAmount(window.DockTransportResources, name);
                double endpointLoss =
                    GetResourceAmount(window.DockEndpointResources, name) -
                    GetResourceAmount(window.UndockEndpointResources, name);

                if (transportGain > ResourceEpsilon && endpointLoss <= ResourceEpsilon)
                {
                    resourceName = name;
                    return true;
                }
            }
            return false;
        }

        /// <summary>
        /// Producer kind gate predicate (design-logistics-claw-producer.md 2.2):
        /// true for a kind no admitted connection producer stamps. DockingPort
        /// and Grapple are the two admitted producers; None is NOT flagged here
        /// (an evidence-less window keeps its pre-claw MissingEndpointProof
        /// reject); Unknown (unrecognized modded coupling, or an unparseable
        /// stored value) and the reserved StockCrossfeed both fail closed.
        /// </summary>
        internal static bool IsUnsupportedConnectionKind(RouteConnectionKind kind)
        {
            return kind != RouteConnectionKind.None
                && kind != RouteConnectionKind.DockingPort
                && kind != RouteConnectionKind.Grapple;
        }

        /// <summary>
        /// M-MIS-5 P2a shuttle-family classifier (plan D5 / verdict C6). Pure:
        /// called only AFTER <see cref="IsUndockedStartOrigin"/> established the
        /// generic undocked-start reject, it decides whether the run is the
        /// RECOGNIZABLE shuttle shape - a docked origin window preceding the run
        /// start, mid-tree - so the reject can carry the specific
        /// <see cref="RouteAnalysisStatus.MidRecordingStartTrimUnsupported"/>
        /// status instead of the generic
        /// <see cref="RouteAnalysisStatus.UndockedStartOrigin"/>. Two signals,
        /// checked in order:
        /// <para>
        /// 1. <c>preceding-window</c> (the dock boundary): with 2+ completed
        /// windows in DockUT order, the FIRST window is an earlier witnessed
        /// docked stretch that fully precedes the run's LAST transfer
        /// (<c>first.UndockUT &lt;= last.DockUT</c>) - the undock -> undock
        /// profile whose depot visit was recorded in-run.
        /// </para>
        /// <para>
        /// 2. <c>mid-tree-origin-proof</c>: a NON-origin source-path leg whose
        /// recording session started docked at a depot (it carries a
        /// <see cref="RouteOriginProof"/>) strictly BEFORE the run's first
        /// witnessed dock - the segment-birth variant of the same shape.
        /// </para>
        /// Anything else stays the generic undocked-start family (fail closed
        /// to status 6; a reject stays a reject either way).
        /// </summary>
        internal static StartTrimShuttleDetection ClassifyStartTrimShuttle(
            IReadOnlyList<RouteConnectionWindow> orderedWindows,
            IReadOnlyList<double> midTreeDockedOriginProofStartUTs)
        {
            var detection = new StartTrimShuttleDetection();
            if (orderedWindows == null || orderedWindows.Count == 0)
                return detection;

            RouteConnectionWindow first = orderedWindows[0];
            RouteConnectionWindow last = orderedWindows[orderedWindows.Count - 1];
            if (first == null || last == null)
                return detection;

            // Signal 1 - the dock boundary: an earlier completed window whose
            // docked stretch fully precedes the run's last transfer. Defensive
            // finite checks: TryOrderWindows already rejects non-finite DockUTs
            // for 2+ windows, but this classifier is directly unit-testable.
            if (orderedWindows.Count >= 2
                && IsFiniteUT(first.DockUT)
                && IsFiniteUT(first.UndockUT)
                && IsFiniteUT(last.DockUT)
                && first.UndockUT <= last.DockUT)
            {
                detection.IsShuttleFamily = true;
                detection.OriginDockUT = first.DockUT;
                detection.Signal = "preceding-window";
                return detection;
            }

            // Signal 2 - a mid-tree docked-origin proof preceding the run's
            // first witnessed dock. The earliest qualifying leg start is the
            // recognized docked-origin moment.
            if (midTreeDockedOriginProofStartUTs != null && IsFiniteUT(first.DockUT))
            {
                double earliest = double.NaN;
                for (int i = 0; i < midTreeDockedOriginProofStartUTs.Count; i++)
                {
                    double startUT = midTreeDockedOriginProofStartUTs[i];
                    if (!IsFiniteUT(startUT) || startUT >= first.DockUT)
                        continue;
                    if (double.IsNaN(earliest) || startUT < earliest)
                        earliest = startUT;
                }
                if (!double.IsNaN(earliest))
                {
                    detection.IsShuttleFamily = true;
                    detection.OriginDockUT = earliest;
                    detection.Signal = "mid-tree-origin-proof";
                }
            }

            return detection;
        }

        /// <summary>
        /// Collects the start UTs of NON-origin source-path recordings carrying
        /// a start-docked origin proof (<see cref="HasDockedOriginProof"/>) -
        /// the mid-tree signal for <see cref="ClassifyStartTrimShuttle"/>.
        /// Returns null when nothing qualifies (also the AnalyzeRecording case:
        /// a single recording IS the origin, so no mid-tree legs exist).
        /// </summary>
        internal static List<double> CollectMidTreeDockedOriginProofStartUTs(
            RecordingTree tree,
            HashSet<string> sourcePathIds,
            Recording originRec)
        {
            if (tree?.Recordings == null || sourcePathIds == null)
                return null;

            List<double> startUTs = null;
            foreach (string recordingId in sourcePathIds)
            {
                if (string.IsNullOrEmpty(recordingId)
                    || !tree.Recordings.TryGetValue(recordingId, out Recording rec)
                    || rec == null
                    || ReferenceEquals(rec, originRec)
                    || !HasDockedOriginProof(rec))
                {
                    continue;
                }

                double startUT = rec.StartUT;
                if (!IsFiniteUT(startUT))
                    continue;

                if (startUTs == null)
                    startUTs = new List<double>();
                startUTs.Add(startUT);
            }
            return startUTs;
        }

        private static bool IsFiniteUT(double ut)
        {
            return !double.IsNaN(ut) && !double.IsInfinity(ut);
        }

        /// <summary>
        /// Gate-site wrapper for <see cref="ClassifyStartTrimShuttle"/>: extracts
        /// the ordered window list from the built manifests and the mid-tree
        /// origin-proof starts from the source path. Runs ONLY inside the two
        /// undocked-start reject branches, so the eligible path pays nothing.
        /// </summary>
        private static StartTrimShuttleDetection DetectStartTrimShuttleAtGate(
            List<PerWindowManifests> built,
            RecordingTree tree,
            HashSet<string> sourcePathIds,
            Recording originRec)
        {
            var windows = new List<RouteConnectionWindow>(built.Count);
            for (int i = 0; i < built.Count; i++)
                windows.Add(built[i].Window);
            List<double> proofStartUTs =
                CollectMidTreeDockedOriginProofStartUTs(tree, sourcePathIds, originRec);
            return ClassifyStartTrimShuttle(windows, proofStartUTs);
        }

        /// <summary>
        /// Builds the status-9 reject result shared by both undocked-start gate
        /// sites (verdict C6: both sites are instrumented). The RejectDetail
        /// names the recognized origin dock UT for the player-facing text.
        /// </summary>
        private static RouteAnalysisResult BuildStartTrimShuttleReject(
            StartTrimShuttleDetection detection,
            PerWindowManifests anchor)
        {
            return new RouteAnalysisResult
            {
                Status = RouteAnalysisStatus.MidRecordingStartTrimUnsupported,
                SourceRecording = anchor.Source,
                ConnectionWindow = anchor.Window,
                RejectDetail = FormatStartTrimShuttleDetail(detection.OriginDockUT)
            };
        }

        /// <summary>
        /// Player-facing detail naming the recognized docked-origin moment,
        /// e.g. <c>"docked origin recorded at UT 100"</c>. Rendered
        /// parenthetically by <c>RouteCreationFormatters.FormatRejectMessage</c>.
        /// </summary>
        internal static string FormatStartTrimShuttleDetail(double originDockUT)
        {
            return "docked origin recorded at UT "
                + originDockUT.ToString("F0", CultureInfo.InvariantCulture);
        }

        private static bool HasEndpointProof(RouteConnectionWindow window)
        {
            return window != null
                && window.TransferTargetVesselPid != 0
                && window.TransferKind != RouteConnectionKind.None
                && window.EndpointAtDock.HasValue
                && window.TransferEndpointSituation >= 0;
        }

        // EC/IntakeAir are the always-ignored environmental-noise resources.
        // The rule text lives on ResourceTransferability.IsAlwaysIgnored (M2
        // D1: the transferability rule has one authority).
        private static bool IsIgnoredResource(string name)
        {
            return ResourceTransferability.IsAlwaysIgnored(name);
        }

        // D2 direction-sensitivity (M2/M3): a PRESENCE detector - "does this
        // window carry ANY resource pickup?" - that deliberately keeps seeing
        // UNDEFINED resource names. NOTE: this is NOT the live eligibility
        // guard. As of M3 Phase 1 it is DEAD in the eligibility flow:
        // AnalyzeWindows no longer calls it, and the former
        // HasMixedPickupDelivery path that used it was deleted. The actual
        // fail-closed protection for an undefined-name pickup is the WIDENED
        // NoDeliveryManifest gate in AnalyzeWindows: an undefined name is
        // dropped from BOTH the load and delivery admission manifests
        // (BuildResourceLoadManifest / BuildResourceDeliveryManifest exclude
        // it), so a pure undefined-name pickup has hasLoad=false AND
        // hasDelivery=false and rejects at the no-delivery-AND-no-load gate.
        // A mod uninstall therefore cannot flip a recorded pickup from
        // rejected into a phantom admitted load term. This method is retained
        // ONLY as a directly-tested presence detector / future hook (the
        // undefined-name direction pin), not the live guard.
        internal static bool HasResourcePickup(RouteConnectionWindow window, out string reason)
        {
            reason = null;

            var keys = new Dictionary<string, double>();
            AddResourceDeliveryKeys(keys, window.DockEndpointResources);
            AddResourceDeliveryKeys(keys, window.UndockEndpointResources);
            AddResourceDeliveryKeys(keys, window.DockTransportResources);
            AddResourceDeliveryKeys(keys, window.UndockTransportResources);

            foreach (string name in keys.Keys)
            {
                if (IsIgnoredResource(name))
                    continue;

                double endpointLoss =
                    GetResourceAmount(window.DockEndpointResources, name) -
                    GetResourceAmount(window.UndockEndpointResources, name);
                double transportGain =
                    GetResourceAmount(window.UndockTransportResources, name) -
                    GetResourceAmount(window.DockTransportResources, name);

                if (endpointLoss > ResourceEpsilon || transportGain > ResourceEpsilon)
                {
                    reason =
                        $"pickup resource={name} " +
                        $"endpointLoss={endpointLoss.ToString("R", CultureInfo.InvariantCulture)} " +
                        $"transportGain={transportGain.ToString("R", CultureInfo.InvariantCulture)}";
                    return true;
                }
            }

            return false;
        }

        internal static Dictionary<string, double> BuildResourceDeliveryManifest(
            RouteConnectionWindow window,
            string recordingId,
            RouteAnalysisLogMode logMode)
        {
            var delivery = new Dictionary<string, double>();
            AddResourceDeliveryKeys(delivery, window.DockEndpointResources);
            AddResourceDeliveryKeys(delivery, window.UndockEndpointResources);
            AddResourceDeliveryKeys(delivery, window.DockTransportResources);
            AddResourceDeliveryKeys(delivery, window.UndockTransportResources);

            var names = new List<string>(delivery.Keys);
            delivery.Clear();

            for (int i = 0; i < names.Count; i++)
            {
                string name = names[i];

                // M2 transferability rule (ResourceTransferability, D1/D2):
                // this is the ADMISSION direction, so two exclusions apply.
                // EC/IntakeAir are environmental noise: never list them as
                // delivered cargo, so an EC-only "delivery" (transport charges
                // the depot's batteries) yields an empty manifest and the
                // candidate is rejected as no-delivery rather than treated as
                // an EC supply run (design section 6); silent, pre-M2
                // behavior. An UNDEFINED name (its defining mod was
                // uninstalled) is excluded AND logged - the recording degrades
                // to NoDeliveryManifest instead of routing a phantom resource,
                // and reinstalling the mod restores it. This admission-side
                // exclusion is itself the fail-closed mechanism: paired with
                // the same exclusion in BuildResourceLoadManifest, an
                // undefined-name pickup yields hasLoad=false AND
                // hasDelivery=false and rejects at AnalyzeWindows's widened
                // no-delivery-AND-no-load gate (a mod uninstall cannot route a
                // phantom resource in EITHER direction). HasResourcePickup is
                // a dead-in-eligibility presence detector, not the guard - see
                // the comment there.
                if (!ResourceTransferability.IsRoutableResource(name, out string excludeReason))
                {
                    if (excludeReason == ResourceTransferability.ReasonUndefined)
                        LogUndefinedResourceExclusion(logMode, name, recordingId);
                    continue;
                }

                double endpointGain =
                    GetResourceAmount(window.UndockEndpointResources, name) -
                    GetResourceAmount(window.DockEndpointResources, name);
                double transportLoss =
                    GetResourceAmount(window.DockTransportResources, name) -
                    GetResourceAmount(window.UndockTransportResources, name);

                if (endpointGain <= ResourceEpsilon || transportLoss <= ResourceEpsilon)
                    continue;

                delivery[name] = Math.Min(endpointGain, transportLoss);
            }

            return delivery.Count > 0 ? delivery : null;
        }

        /// <summary>
        /// M3 pickup-direction load manifest (plan D2, item 1): the EXACT
        /// sign-flip mirror of <see cref="BuildResourceDeliveryManifest"/>. Per
        /// routable resource name, <c>loaded = min(endpointLoss, transportGain)</c>
        /// where <c>endpointLoss = DockEndpoint - UndockEndpoint</c> (cargo that
        /// left the endpoint across the window) and
        /// <c>transportGain = UndockTransport - DockTransport</c> (cargo that
        /// arrived on the transport). Admit a name ONLY when BOTH terms exceed
        /// the epsilon (both witness the same flow). This is the ADMISSION
        /// direction: EC/IntakeAir and UNDEFINED names are EXCLUDED exactly as
        /// the delivery builder excludes them (an undefined name is logged once
        /// and dropped; reinstalling the mod restores it). This undefined-name
        /// exclusion, paired with the same exclusion in
        /// <see cref="BuildResourceDeliveryManifest"/>, is the D2 fail-closed
        /// mechanism: a pure undefined-name pickup produces hasLoad=false AND
        /// hasDelivery=false and rejects at <see cref="AnalyzeWindows"/>'s
        /// widened no-delivery-AND-no-load (<see cref="RouteAnalysisStatus.NoDeliveryManifest"/>)
        /// gate, so a mod uninstall can never flip a recorded pickup from
        /// rejected into a phantom admitted load term. (<see cref="HasResourcePickup"/>
        /// keeps undefined names visible but is dead in the eligibility flow;
        /// it is NOT the guard.) Returns null when no resource pickup is
        /// witnessed.
        /// </summary>
        internal static Dictionary<string, double> BuildResourceLoadManifest(
            RouteConnectionWindow window,
            string recordingId,
            RouteAnalysisLogMode logMode)
        {
            var load = new Dictionary<string, double>();
            AddResourceDeliveryKeys(load, window.DockEndpointResources);
            AddResourceDeliveryKeys(load, window.UndockEndpointResources);
            AddResourceDeliveryKeys(load, window.DockTransportResources);
            AddResourceDeliveryKeys(load, window.UndockTransportResources);

            var names = new List<string>(load.Keys);
            load.Clear();

            for (int i = 0; i < names.Count; i++)
            {
                string name = names[i];

                // Same admission-direction exclusions as the delivery builder:
                // EC/IntakeAir (environmental noise) and undefined names are
                // dropped, undefined names logged. Dropping the undefined name
                // from BOTH manifests is what makes the no-delivery-AND-no-load
                // gate the fail-closed guard (see the summary above).
                if (!ResourceTransferability.IsRoutableResource(name, out string excludeReason))
                {
                    if (excludeReason == ResourceTransferability.ReasonUndefined)
                        LogUndefinedResourceExclusion(logMode, name, recordingId);
                    continue;
                }

                double endpointLoss =
                    GetResourceAmount(window.DockEndpointResources, name) -
                    GetResourceAmount(window.UndockEndpointResources, name);
                double transportGain =
                    GetResourceAmount(window.UndockTransportResources, name) -
                    GetResourceAmount(window.DockTransportResources, name);

                if (endpointLoss <= ResourceEpsilon || transportGain <= ResourceEpsilon)
                    continue;

                load[name] = Math.Min(endpointLoss, transportGain);
            }

            return load.Count > 0 ? load : null;
        }

        /// <summary>
        /// M3 full-run flow closure (plan D3). Per resource:
        /// <c>consumed := launched + Sum(loaded) + Sum(harvested) - Sum(delivered) - residual</c>.
        /// Terms: <paramref name="launched"/> = the anchor run manifest's
        /// <c>StartTransportResources</c> (0 for a docked / harvest start);
        /// <paramref name="residual"/> = the transport's POST-window cargo
        /// (<c>window.UndockTransportResources</c>) - the actual run-end transport
        /// state for a single-window run, NOT the anchor leg's mid-run END
        /// manifest (which, when the anchor leg ends AT the dock, still contains
        /// the about-to-be-delivered cargo and would double-subtract delivered);
        /// <paramref name="harvested"/> = the M2 harvested manifest;
        /// <paramref name="loadedWindows"/> / <paramref name="deliveredWindows"/>
        /// sum over the window LISTS (length 1 in M3a; the list shape makes M4
        /// multi-window a fill-in, not a rewrite). Returns NOT-closed only when
        /// some resource's pre-clamp slack is &lt; -<see cref="RouteHarvestAnalysis.GainEpsilon"/>
        /// (over-delivery / phantom cargo: delivered + residual exceed arrived).
        /// A POSITIVE slack is legitimate burn / consumption and closes. The scan
        /// is ordinal so the FIRST offending resource is deterministic. Pure; the
        /// caller presence-gates it on a resolved anchor manifest (OQ2) - the
        /// window-direction classification already admitted any pickup
        /// window-locally, so a skipped closure never drops cargo.
        /// </summary>
        internal static FlowClosureResult ComputeFlowClosure(
            Dictionary<string, double> launched,
            List<Dictionary<string, double>> loadedWindows,
            Dictionary<string, double> harvested,
            List<Dictionary<string, double>> deliveredWindows,
            Dictionary<string, double> residual)
        {
            return ComputeFlowClosure(launched, loadedWindows, harvested, deliveredWindows, residual, null);
        }

        /// <summary>
        /// <see cref="ComputeFlowClosure(Dictionary{string, double}, List{Dictionary{string, double}}, Dictionary{string, double}, List{Dictionary{string, double}}, Dictionary{string, double})"/>
        /// with the harvest windows' edge slack (HARVEST-WINDOW-EDGE-FRAME,
        /// <see cref="HarvestGainCheckResult.HarvestEdgeSlack"/>) added to the
        /// over-delivery tolerance per resource. Null means none.
        /// </summary>
        internal static FlowClosureResult ComputeFlowClosure(
            Dictionary<string, double> launched,
            List<Dictionary<string, double>> loadedWindows,
            Dictionary<string, double> harvested,
            List<Dictionary<string, double>> deliveredWindows,
            Dictionary<string, double> residual,
            Dictionary<string, double> edgeSlack)
        {
            // Union of every resource name that appears in any term, skipping
            // the always-ignored environmental resources (EC/IntakeAir never
            // participate in the balance).
            var names = new HashSet<string>(StringComparer.Ordinal);
            AddDictNames(names, launched);
            AddDictNames(names, residual);
            AddDictNames(names, harvested);
            AddWindowListNames(names, loadedWindows);
            AddWindowListNames(names, deliveredWindows);

            var ordered = new List<string>(names);
            ordered.Sort(StringComparer.Ordinal);

            for (int i = 0; i < ordered.Count; i++)
            {
                string name = ordered[i];
                if (ResourceTransferability.IsAlwaysIgnored(name))
                    continue;

                double launchedAmount = 0.0;
                launched?.TryGetValue(name, out launchedAmount);
                double residualAmount = 0.0;
                residual?.TryGetValue(name, out residualAmount);
                double loaded = SumWindowList(loadedWindows, name);
                double delivered = SumWindowList(deliveredWindows, name);
                double harvestedAmount = 0.0;
                harvested?.TryGetValue(name, out harvestedAmount);

                double slack =
                    launchedAmount + loaded + harvestedAmount - delivered - residualAmount;

                // Over-delivery: more cargo left the transport (delivered +
                // residual) than ever arrived (launched + loaded + harvested),
                // beyond the frame of production the harvest windows' edges
                // could not witness.
                double edge = 0.0;
                edgeSlack?.TryGetValue(name, out edge);
                if (slack < -(RouteHarvestAnalysis.GainEpsilon + edge))
                {
                    double over = -slack;
                    return new FlowClosureResult
                    {
                        Closes = false,
                        OffendingResource = name,
                        UnaccountedQuantity = over,
                        RejectDetail = FormatClosureDetail(name, over)
                    };
                }
            }

            return FlowClosureResult.Closed();
        }

        /// <summary>
        /// Projects a <see cref="ResourceAmount"/> manifest down to a flat
        /// name-&gt;amount dictionary for <see cref="ComputeFlowClosure"/>.
        /// Returns null for a null input (the closure tolerates null terms).
        /// </summary>
        internal static Dictionary<string, double> ToAmountDict(
            Dictionary<string, ResourceAmount> manifest)
        {
            if (manifest == null)
                return null;
            var dict = new Dictionary<string, double>(StringComparer.Ordinal);
            foreach (KeyValuePair<string, ResourceAmount> kvp in manifest)
            {
                if (!string.IsNullOrEmpty(kvp.Key))
                    dict[kvp.Key] = kvp.Value.amount;
            }
            return dict;
        }

        /// <summary>
        /// The flow-closure reject detail shown to the player, e.g.
        /// <c>"Ore: 30.0 over-delivered"</c> (InvariantCulture); mirrors
        /// <see cref="RouteHarvestAnalysis.FormatGainDetail"/>'s shape.
        /// </summary>
        internal static string FormatClosureDetail(string name, double overDelivered)
        {
            return string.Format(CultureInfo.InvariantCulture,
                "{0}: {1:F1} over-delivered",
                string.IsNullOrEmpty(name) ? "unknown" : name, overDelivered);
        }

        private static void AddDictNames(
            HashSet<string> names, Dictionary<string, double> manifest)
        {
            if (manifest == null)
                return;
            foreach (string name in manifest.Keys)
            {
                if (!string.IsNullOrEmpty(name))
                    names.Add(name);
            }
        }

        private static void AddWindowListNames(
            HashSet<string> names, List<Dictionary<string, double>> windows)
        {
            if (windows == null)
                return;
            for (int i = 0; i < windows.Count; i++)
                AddDictNames(names, windows[i]);
        }

        private static double SumWindowList(
            List<Dictionary<string, double>> windows, string name)
        {
            if (windows == null)
                return 0.0;
            double total = 0.0;
            for (int i = 0; i < windows.Count; i++)
            {
                if (windows[i] != null && windows[i].TryGetValue(name, out double v))
                    total += v;
            }
            return total;
        }

        // M2 logging plan row 1: the undefined-name admission skip. One-shot
        // callers (Diagnostic: commit-time / the Create Route dialog) log per
        // name at Info; the ~1/second candidate sweep (Quiet) folds into one
        // shared rate-limited key so the poll cannot spam. Per-name logging is
        // fine in Diagnostic mode: distinct resource names per window are
        // bounded well under the ~20-item batch-counter threshold.
        private static void LogUndefinedResourceExclusion(
            RouteAnalysisLogMode logMode,
            string name,
            string recordingId)
        {
            string message =
                $"Resource excluded: name={name} " +
                $"reason={ResourceTransferability.ReasonUndefined} " +
                $"recording={recordingId ?? "<none>"}";

            if (logMode == RouteAnalysisLogMode.Diagnostic)
                ParsekLog.Info(RouteOrchestrator.Tag, message);
            else
                ParsekLog.VerboseRateLimited(
                    RouteOrchestrator.Tag, "resource-excluded-undefined", message);
        }

        private static void AddResourceDeliveryKeys(
            Dictionary<string, double> keys,
            Dictionary<string, ResourceAmount> manifest)
        {
            if (manifest == null)
                return;

            foreach (string name in manifest.Keys)
            {
                if (!string.IsNullOrEmpty(name) && !keys.ContainsKey(name))
                    keys[name] = 0.0;
            }
        }

        private static double GetResourceAmount(
            Dictionary<string, ResourceAmount> manifest,
            string name)
        {
            return manifest != null && manifest.TryGetValue(name, out ResourceAmount amount)
                ? amount.amount
                : 0.0;
        }

        /// <summary>
        /// Internal (not private) for the same reason its pickup mirror
        /// <see cref="BuildInventoryLoadManifest"/> is: the in-game
        /// <c>RouteDockCapture</c> cells assert the inventory delivery manifest
        /// of a window they just produced live, and routing that through
        /// <see cref="AnalyzeTree"/> would make the assertion depend on the
        /// host fixture's origin workflow gate rather than on the capture path
        /// under test.
        /// </summary>
        internal static List<InventoryPayloadItem> BuildInventoryDeliveryManifest(
            RouteConnectionWindow window)
        {
            Dictionary<string, InventoryPayloadItem> deliveredByIdentity =
                BuildInventoryMap(window.UndockEndpointInventory);
            AddInventoryKeys(deliveredByIdentity, window.DockEndpointInventory);
            AddInventoryKeys(deliveredByIdentity, window.DockTransportInventory);
            AddInventoryKeys(deliveredByIdentity, window.UndockTransportInventory);

            if (deliveredByIdentity.Count == 0)
                return null;

            var identities = new List<string>(deliveredByIdentity.Keys);
            var delivery = new List<InventoryPayloadItem>();
            for (int i = 0; i < identities.Count; i++)
            {
                string identity = identities[i];
                int endpointGain =
                    GetInventoryQuantity(window.UndockEndpointInventory, identity) -
                    GetInventoryQuantity(window.DockEndpointInventory, identity);
                int transportLoss =
                    GetInventoryQuantity(window.DockTransportInventory, identity) -
                    GetInventoryQuantity(window.UndockTransportInventory, identity);

                int delivered = Math.Min(endpointGain, transportLoss);
                if (delivered <= 0)
                    continue;

                int endpointSlotsGain =
                    GetInventorySlots(window.UndockEndpointInventory, identity) -
                    GetInventorySlots(window.DockEndpointInventory, identity);

                InventoryPayloadItem source = deliveredByIdentity[identity];
                InventoryPayloadItem item = source.DeepClone();
                item.Quantity = delivered;
                item.SlotsTaken = Math.Max(0, endpointSlotsGain);
                SetStoredPartQuantity(item.StoredPartSnapshot, delivered);
                delivery.Add(item);
            }

            delivery.Sort((a, b) => string.Compare(a.IdentityHash, b.IdentityHash, StringComparison.Ordinal));
            return delivery.Count > 0 ? delivery : null;
        }

        /// <summary>
        /// M3 inventory pickup load manifest (plan D7, Phase 5): the EXACT
        /// sign-flip mirror of <see cref="BuildInventoryDeliveryManifest"/>. Per
        /// <see cref="InventoryPayloadItem.IdentityHash"/> (the KIND key -
        /// stored cargo is generic, 2026-09-02 ruling),
        /// <c>loaded = min(endpointLoss, transportGain)</c> where
        /// <c>endpointLoss = DockEndpoint - UndockEndpoint</c> (stored parts that
        /// left the endpoint across the window) and
        /// <c>transportGain = UndockTransport - DockTransport</c> (stored parts
        /// that arrived on the transport). Admit an identity ONLY when BOTH terms
        /// are positive (both witness the same move). The identity is carried
        /// intact: the returned <see cref="InventoryPayloadItem"/> deep-clones the
        /// source payload (StoredPartSnapshot, StoredResources, PartName,
        /// VariantName, IdentityHash) with the loaded quantity / endpoint-side
        /// slots-lost set, mirroring the delivery builder's identity handling.
        /// The transport side is the gain witness; the SOURCE-side payload
        /// (DockEndpointInventory, the depot's own STOREDPART) is the canonical
        /// copy carried so the Phase-5 source probe + remove writer match against
        /// the depot's own stored geometry. Returns null when no inventory pickup
        /// is witnessed. The window-local closure (an unwitnessed
        /// transport gain) is enforced separately by
        /// <see cref="HasUnwitnessedInventoryGain"/> BEFORE this admits.
        /// </summary>
        internal static List<InventoryPayloadItem> BuildInventoryLoadManifest(
            RouteConnectionWindow window)
        {
            // Source-side canonical copies: the DEPOT'S OWN stored part is the
            // payload the Phase-5 source probe + remove writer match against, so
            // seed the identity map from the endpoint inventories first (the
            // delivery builder seeds from UndockEndpoint = the gain side; the
            // pickup mirror seeds from the endpoint LOSS side = DockEndpoint).
            Dictionary<string, InventoryPayloadItem> loadedByIdentity =
                BuildInventoryMap(window.DockEndpointInventory);
            AddInventoryKeys(loadedByIdentity, window.UndockEndpointInventory);
            AddInventoryKeys(loadedByIdentity, window.DockTransportInventory);
            AddInventoryKeys(loadedByIdentity, window.UndockTransportInventory);

            if (loadedByIdentity.Count == 0)
                return null;

            var identities = new List<string>(loadedByIdentity.Keys);
            var load = new List<InventoryPayloadItem>();
            for (int i = 0; i < identities.Count; i++)
            {
                string identity = identities[i];
                int endpointLoss =
                    GetInventoryQuantity(window.DockEndpointInventory, identity) -
                    GetInventoryQuantity(window.UndockEndpointInventory, identity);
                int transportGain =
                    GetInventoryQuantity(window.UndockTransportInventory, identity) -
                    GetInventoryQuantity(window.DockTransportInventory, identity);

                int loaded = Math.Min(endpointLoss, transportGain);
                if (loaded <= 0)
                    continue;

                int endpointSlotsLost =
                    GetInventorySlots(window.DockEndpointInventory, identity) -
                    GetInventorySlots(window.UndockEndpointInventory, identity);

                InventoryPayloadItem source = loadedByIdentity[identity];
                InventoryPayloadItem item = source.DeepClone();
                item.Quantity = loaded;
                item.SlotsTaken = Math.Max(0, endpointSlotsLost);
                SetStoredPartQuantity(item.StoredPartSnapshot, loaded);
                load.Add(item);
            }

            load.Sort((a, b) => string.Compare(a.IdentityHash, b.IdentityHash, StringComparison.Ordinal));
            return load.Count > 0 ? load : null;
        }

        /// <summary>
        /// M3 window-local inventory closure (plan D7 / OQ3, Phase 5): stored
        /// cargo has NO harvested provenance, so a transport inventory GAIN with
        /// NO matching endpoint LOSS is unwitnessed cargo and MUST fail closed.
        /// The unit of matching is the KIND key (2026-09-02 ruling; see
        /// <see cref="VesselSnapshotOps.ComputeInventoryPayloadKindKey"/>), NOT an
        /// individual fingerprint: a stored part that stock re-serialized in
        /// transit is the same kind on both sides of the move. Per kind, the
        /// WITNESSED load term is
        /// <c>min(endpointLoss, transportGain)</c>; the UNWITNESSED gain is
        /// <c>transportGain - loaded == transportGain - min(endpointLoss, transportGain)</c>
        /// which is positive exactly when <c>transportGain > endpointLoss</c> (the
        /// transport gained more than the endpoint gave). Returns true on the
        /// FIRST identity (ordinal order, deterministic) with an unwitnessed gain,
        /// naming it + the unwitnessed quantity in <paramref name="reason"/>. A
        /// clean pickup (gain fully matched by an endpoint loss) returns false and
        /// admits via <see cref="BuildInventoryLoadManifest"/>. This is the
        /// inventory analogue of the resource <c>FlowDoesNotClose</c> over-supply
        /// reject, scoped window-locally because inventory carries no full-run
        /// closure (OQ3 defers Start/EndTransportInventory).
        /// </summary>
        internal static bool HasUnwitnessedInventoryGain(
            RouteConnectionWindow window, out string reason)
        {
            reason = null;

            Dictionary<string, InventoryPayloadItem> identities =
                BuildInventoryMap(window.DockEndpointInventory);
            AddInventoryKeys(identities, window.UndockEndpointInventory);
            AddInventoryKeys(identities, window.DockTransportInventory);
            AddInventoryKeys(identities, window.UndockTransportInventory);

            var ordered = new List<string>(identities.Keys);
            ordered.Sort(StringComparer.Ordinal);

            for (int i = 0; i < ordered.Count; i++)
            {
                string identity = ordered[i];
                int endpointLoss =
                    GetInventoryQuantity(window.DockEndpointInventory, identity) -
                    GetInventoryQuantity(window.UndockEndpointInventory, identity);
                int transportGain =
                    GetInventoryQuantity(window.UndockTransportInventory, identity) -
                    GetInventoryQuantity(window.DockTransportInventory, identity);

                if (transportGain <= 0)
                    continue;

                int witnessed = Math.Min(Math.Max(0, endpointLoss), transportGain);
                int unwitnessed = transportGain - witnessed;
                if (unwitnessed > 0)
                {
                    InventoryPayloadItem sample =
                        identities.TryGetValue(identity, out InventoryPayloadItem s) ? s : null;
                    reason =
                        $"inventory={identity} " +
                        $"part={(string.IsNullOrEmpty(sample?.PartName) ? "<unknown>" : sample.PartName)} " +
                        $"variant={(string.IsNullOrEmpty(sample?.VariantName) ? "<none>" : sample.VariantName)} " +
                        $"transportGain={transportGain.ToString(CultureInfo.InvariantCulture)} " +
                        $"endpointLoss={endpointLoss.ToString(CultureInfo.InvariantCulture)} " +
                        $"unwitnessed={unwitnessed.ToString(CultureInfo.InvariantCulture)}";
                    return true;
                }
            }

            return false;
        }

        private static Dictionary<string, InventoryPayloadItem> BuildInventoryMap(
            List<InventoryPayloadItem> items)
        {
            var map = new Dictionary<string, InventoryPayloadItem>();
            AddInventoryKeys(map, items);
            return map;
        }

        private static void AddInventoryKeys(
            Dictionary<string, InventoryPayloadItem> map,
            List<InventoryPayloadItem> items)
        {
            if (map == null || items == null)
                return;

            for (int i = 0; i < items.Count; i++)
            {
                InventoryPayloadItem item = items[i];
                if (item == null || string.IsNullOrEmpty(item.IdentityHash))
                    continue;

                if (!map.ContainsKey(item.IdentityHash))
                    map[item.IdentityHash] = item;
            }
        }

        private static int GetInventoryQuantity(
            List<InventoryPayloadItem> items,
            string identity)
        {
            if (items == null || string.IsNullOrEmpty(identity))
                return 0;

            int total = 0;
            for (int i = 0; i < items.Count; i++)
            {
                InventoryPayloadItem item = items[i];
                if (item != null && item.IdentityHash == identity)
                    total += item.Quantity;
            }
            return total;
        }

        private static int GetInventorySlots(
            List<InventoryPayloadItem> items,
            string identity)
        {
            if (items == null || string.IsNullOrEmpty(identity))
                return 0;

            int total = 0;
            for (int i = 0; i < items.Count; i++)
            {
                InventoryPayloadItem item = items[i];
                if (item != null && item.IdentityHash == identity)
                    total += item.SlotsTaken;
            }
            return total;
        }

        private static void SetStoredPartQuantity(ConfigNode storedPart, int quantity)
        {
            if (storedPart == null)
                return;

            storedPart.SetValue(
                "quantity",
                quantity.ToString(CultureInfo.InvariantCulture),
                true);
        }

        internal static HashSet<string> CollectSourcePathRecordingIds(RecordingTree tree)
        {
            if (tree?.Recordings == null || tree.Recordings.Count == 0)
                return null;

            // When ActiveRecordingId is empty — typical after the player
            // switches vessels before committing, which nulls
            // activeTree.ActiveRecordingId in ParsekFlight.OnVesselSwitchComplete
            // (line 3029, transitioning the old recorder to background) — the
            // leaf-to-root walk from RootRecordingId finds only the root
            // itself, so a route window on a non-root branch (e.g. a
            // dock-merged child) is invisible. Fall back to every recording in
            // the tree: for v0 single-route eligibility we just need to know
            // whether ANY recording carries a complete RouteConnectionWindow,
            // and committed trees never carry orphaned debris that would
            // misclassify.
            if (string.IsNullOrEmpty(tree.ActiveRecordingId))
            {
                var all = new HashSet<string>();
                foreach (string id in tree.Recordings.Keys)
                {
                    if (!string.IsNullOrEmpty(id))
                        all.Add(id);
                }
                return all.Count > 0 ? all : null;
            }

            string leafId = tree.ActiveRecordingId;

            var branchPointsById = new Dictionary<string, BranchPoint>();
            if (tree.BranchPoints != null)
            {
                for (int i = 0; i < tree.BranchPoints.Count; i++)
                {
                    BranchPoint bp = tree.BranchPoints[i];
                    if (bp != null && !string.IsNullOrEmpty(bp.Id))
                        branchPointsById[bp.Id] = bp;
                }
            }

            var path = new HashSet<string>();
            var pending = new Stack<string>();
            pending.Push(leafId);

            while (pending.Count > 0)
            {
                string recId = pending.Pop();
                if (string.IsNullOrEmpty(recId) || !path.Add(recId))
                    continue;

                if (!tree.Recordings.TryGetValue(recId, out Recording rec))
                    continue;

                if (string.IsNullOrEmpty(rec.ParentBranchPointId))
                {
                    // A later segment of a recording split names no branch point: the way
                    // back is the previous segment of its chain.
                    Recording predecessor = RouteHarvestAnalysis.FindChainPredecessor(tree, rec);
                    if (predecessor != null)
                        pending.Push(predecessor.RecordingId);
                    continue;
                }

                if (!branchPointsById.TryGetValue(rec.ParentBranchPointId, out BranchPoint bp) ||
                    bp.ParentRecordingIds == null)
                {
                    continue;
                }

                for (int i = 0; i < bp.ParentRecordingIds.Count; i++)
                    pending.Push(bp.ParentRecordingIds[i]);
            }

            return path;
        }
    }
}
