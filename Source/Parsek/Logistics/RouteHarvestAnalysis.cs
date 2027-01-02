using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek.Logistics
{
    /// <summary>
    /// Outcome of the M2 transport-gain admission check
    /// (<see cref="RouteHarvestAnalysis.CheckTransportGains"/>).
    /// </summary>
    internal enum HarvestGainOutcome
    {
        /// <summary>
        /// The presence gate is unsatisfied (a lineage leg lacks a COMPLETE
        /// run manifest - absent, voided, or start-only) or the lineage could
        /// not be resolved unambiguously. The analysis must run the LEGACY
        /// path, exactly as it did before M2.
        /// </summary>
        LegacyFallback = 0,
        /// <summary>Every positive transport gain is covered by witnessed harvest.</summary>
        Covered = 1,
        /// <summary>At least one positive gain has no witnessed source (fail closed).</summary>
        UntrackedGain = 2,
    }

    /// <summary>
    /// Result of <see cref="RouteHarvestAnalysis.CheckTransportGains"/>. On
    /// <see cref="HarvestGainOutcome.UntrackedGain"/> the reject fields name
    /// the FIRST offending resource (ordinal order, deterministic) and the
    /// formatted detail string; on <see cref="HarvestGainOutcome.Covered"/>
    /// the harvested manifest carries the witnessed per-resource totals over
    /// the checked span (windows + bridged boundary deltas) for the D8 debit
    /// reduction and the refined undocked-start gate.
    /// </summary>
    internal sealed class HarvestGainCheckResult
    {
        public HarvestGainOutcome Outcome;
        /// <summary>Why the check degraded to legacy (LegacyFallback only).</summary>
        public string LegacyReason;
        public string RejectResource;
        public double RejectGained;
        public double RejectHarvested;
        /// <summary>Formatted reject detail, e.g. "Ore: 120.0 gained, 100.0 harvested".</summary>
        public string RejectDetail;
        /// <summary>
        /// In-span harvest windows and bridged boundaries left uncredited because
        /// stock's Infinite propellant or Infinite electricity cheat was on
        /// (<see cref="RouteHarvestWindow.FreeInputsCheat"/>, todo
        /// CHEAT-INFINITE-PROPELLANT-SUPPLY-ROUTE).
        /// </summary>
        public int FreeInputsCheatSkipped;
        /// <summary>Witnessed harvested totals per routable resource within the checked span.</summary>
        public Dictionary<string, double> HarvestedManifest;
        /// <summary>
        /// <see cref="HarvestedManifest"/> with every window and bridge limited to
        /// what the converters could plausibly produce over its duration
        /// (HARVEST-ROUTE-PLAUSIBILITY-CAP). The route's per-run CREDIT reads this;
        /// the gain and flow checks keep reading the witnessed totals, because a
        /// catch-up burst is real cargo that did arrive - it just must not be
        /// promised again every cycle.
        /// </summary>
        public Dictionary<string, double> PlausibleHarvestedManifest;
        /// <summary>The resources whose witnessed harvest exceeded the plausible amount (ordinal order).</summary>
        public List<HarvestCapEntry> HarvestCaps;
        /// <summary>
        /// The input the transport's converters turned into route cargo over the
        /// checked span (owner ruling 2026-12-19, "Charge the converted input";
        /// <see cref="RouteHarvestCapture.ComputeWindowConvertedInputs"/> summed over the
        /// same windows and bridges as <see cref="HarvestedManifest"/>), witnessed.
        /// The harvest-origin verdict reads it: harvest must cover it as well as the
        /// delivery. Empty (never null) once the check engaged.
        /// </summary>
        public Dictionary<string, double> ConvertedInputManifest;
        /// <summary>
        /// <see cref="ConvertedInputManifest"/> scaled by each window's plausible share
        /// of its output, the per-run figure the route's source is charged for beside
        /// the D8 debit (it pairs with <see cref="PlausibleHarvestedManifest"/>).
        /// </summary>
        public Dictionary<string, double> PlausibleConvertedInputManifest;
        /// <summary>
        /// Per-resource production the in-span windows can miss at their edges
        /// (HARVEST-WINDOW-EDGE-FRAME, <see cref="RouteHarvestCapture.ComputeWindowEdgeSlack"/>
        /// summed). A tolerance, never a credit: the gain verdict, the flow closure and
        /// the refined undocked-start gate add it to their epsilon, and the delivery
        /// clamp does not report a cap inside it; and <c>RouteBuilder</c> drops a docked
        /// depot's debit that is no larger than it once the harvest has paid
        /// (ROUTE-REFINED-CARGO-FRAME-RESIDUE). It never enters
        /// <see cref="HarvestedManifest"/> or <see cref="PlausibleHarvestedManifest"/>,
        /// so the route credit never exceeds what was witnessed. Empty (never null) once the check engaged.
        /// </summary>
        public Dictionary<string, double> HarvestEdgeSlack;
        /// <summary>The gain-anchor lineage leg (diagnostics + logging).</summary>
        public Recording AnchorLeg;
        /// <summary>
        /// Earliest in-span harvest window by StartUT - the D7 harvest-origin
        /// display endpoint source (open-time location). Null when no window
        /// fell inside the checked span.
        /// </summary>
        public RouteHarvestWindow FirstHarvestWindow;

        internal static HarvestGainCheckResult Legacy(string reason)
        {
            return new HarvestGainCheckResult
            {
                Outcome = HarvestGainOutcome.LegacyFallback,
                LegacyReason = reason
            };
        }
    }

    /// <summary>
    /// Pure gain-side flow-closure check for Supply Run analysis (M2 / plan
    /// D6): every positive between-window transport gain must be covered by
    /// witnessed harvest windows (plus the D5 bridged boundary deltas), else
    /// the recording is rejected naming the unaccounted quantity. ENGAGED only
    /// when every lineage leg carries a COMPLETE <see cref="RouteRunCargoManifest"/>
    /// (start half non-null AND <c>EndCaptured</c>); any absent / voided /
    /// start-only manifest degrades the whole tree to the legacy analysis.
    ///
    /// <para><b>Lineage</b> walks parents from the window-carrying source
    /// recording via <c>ParentBranchPointId</c> / <c>BranchPoint.ParentRecordingIds</c>
    /// (falling back to the chain-segment <c>ParentRecordingId</c> link when no
    /// branch point exists), disambiguating multi-parent merge points by
    /// part-pid overlap with the window's <c>TransportPartPersistentIds</c> -
    /// the depot's background leg never enters. PersistentIds are craft-baked,
    /// not launch-unique, which is exactly why scope ambiguity falls back to
    /// legacy with a log and NEVER picks the larger overlap.</para>
    ///
    /// <para><b>Anchor</b> (round-2 correction 2): NOT the tree root. The
    /// backward walk starts at the latest PRE-DOCK lineage leg (the transport's
    /// arrival leg; the dock-merge child starts AT the dock and is never an
    /// anchor candidate - its start manifest is scoped to the combined
    /// transport+endpoint stack) and extends EARLIER across a seam only while
    /// the earlier leg's run-manifest pid scope MATCHES the window scope, or
    /// is a superset AND the seam is a chain/continuation boundary - never
    /// across an Undock/Dock/Board branch point (save the grab and release of
    /// a structural grapple hold, where only the grabbed object's parts come and
    /// go), and never across a Launch /
    /// Terminal boundary (a Launch BP means a NEW flight started; craft-baked
    /// pids would otherwise extend the anchor into the previous launch). In
    /// practice: a start-docked depot run anchors at the undock-split child
    /// (the walk stops at the Undock BP, so depot tanks never mask gains); a
    /// KSC launch anchors at the root (scope superset covers jettisoned
    /// boosters; <c>max(0, ...)</c> clamps booster-fuel losses).</para>
    ///
    /// <para><b>Harvested</b> sums only windows with
    /// <c>StartUT &gt;= anchorLeg.StartUT</c> and <c>&lt;= window.DockUT</c>
    /// (pre-anchor windows must not inflate the total - fail-open mask), plus
    /// the D5 bridged boundary deltas: a positive leg-N+1-start minus
    /// leg-N-end delta counts as harvested iff (a) the seam lies STRICTLY
    /// before the dock (the dock-merge child's start manifest is NEVER a
    /// bridge operand - bridging across the dock seam would credit the
    /// endpoint's entire inventory as harvested), (b) BOTH legs' pid scopes
    /// MATCH, and (c) a window was open at the boundary
    /// (<c>ClosedAtRecordingStop</c> on N or <c>OpenedAtRecordingStart</c> on
    /// N+1). Undefined-name positive gains count as UNACCOUNTED (plan D2:
    /// admission-direction outputs exclude undefined names, so harvested[r]
    /// is 0 for them and the check fails closed).</para>
    /// </summary>
    internal static class RouteHarvestAnalysis
    {
        private const string Tag = "Route";

        /// <summary>
        /// Gain/harvest comparison epsilon. Wider than the engine's per-window
        /// 1e-9 because harvested totals SUM positive deltas across several
        /// windows and bridges, accumulating double rounding well above 1e-9
        /// at tank-scale magnitudes; 1e-6 units is still far below any
        /// meaningful cargo quantity.
        /// </summary>
        internal const double GainEpsilon = 1e-6;

        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;

        /// <summary>
        /// One lineage leg plus the seam connecting it to its PARENT (the
        /// previous element in oldest-first order). The root-most leg has
        /// <see cref="HasParentSeam"/> false.
        /// </summary>
        internal struct LineageLeg
        {
            public Recording Rec;
            public bool HasParentSeam;
            /// <summary>True when the parent link is the chain-segment ParentRecordingId (no branch point).</summary>
            public bool ChainSeam;
            /// <summary>Branch-point type of the parent seam (valid when HasParentSeam and not ChainSeam).</summary>
            public BranchPointType SeamType;
        }

        /// <summary>
        /// The full check: lineage, presence gate, anchor, gains vs harvested.
        /// Pure except for logging. <paramref name="tree"/> may be null
        /// (legacy single-recording analysis) - the lineage is then the source
        /// recording alone, and any parent link forces the legacy fallback.
        ///
        /// <para>M3 composition (plan D3 / item 7): the loaded amounts are the pickup
        /// LOAD manifests
        /// (<see cref="RouteAnalysisEngine.BuildResourceLoadManifest"/>). A pickup
        /// window LEGITIMATELY raises the dock transport above the anchor start, so
        /// without this term the gain check would false-reject a pickup window as
        /// <see cref="HarvestGainOutcome.UntrackedGain"/> BEFORE the M3 flow
        /// closure ever runs. The loaded term is folded into the COVERED totals
        /// (a third witnessed source alongside harvest windows + boundary
        /// bridges); it does NOT inflate the harvested-only manifest the D8 debit
        /// reduction / refined undocked-start gate read
        /// (<see cref="HarvestGainCheckResult.HarvestedManifest"/> stays
        /// harvest-only). The four-arg overload covers nothing: a
        /// delivery-only window.</para>
        /// </summary>
        internal static HarvestGainCheckResult CheckTransportGains(
            RecordingTree tree,
            Recording source,
            RouteConnectionWindow window,
            RouteAnalysisLogMode logMode)
        {
            return CheckTransportGains(tree, source, window, logMode, _ => null);
        }

        /// <summary>
        /// The gain is measured from the anchor leg's start, so only
        /// cargo loaded at or after that leg can explain it, and which leg that is comes out
        /// of the lineage walk here. <paramref name="loadedFromAnchor"/> is asked for the
        /// load to cover once the anchor leg is known (null answer: nothing loaded).
        /// </summary>
        internal static HarvestGainCheckResult CheckTransportGains(
            RecordingTree tree,
            Recording source,
            RouteConnectionWindow window,
            RouteAnalysisLogMode logMode,
            Func<Recording, Dictionary<string, double>> loadedFromAnchor)
        {
            if (!TryResolveHarvestLineage(tree, source, window, logMode,
                    out HarvestLineageResolution resolution, out HarvestGainCheckResult fallback))
                return fallback;

            List<LineageLeg> lineage = resolution.Lineage;
            int anchorIdx = resolution.AnchorIdx;
            int arrivalIdx = resolution.ArrivalIdx;
            Recording anchorLeg = resolution.AnchorLeg;
            double dockUT = resolution.DockUT;

            Dictionary<string, double> harvested = ComputeHarvestedTotals(
                lineage, anchorIdx, arrivalIdx, anchorLeg.StartUT, dockUT,
                out RouteHarvestWindow firstWindow,
                out Dictionary<string, double> plausible,
                out Dictionary<string, double> edgeSlack,
                out int freeInputsCheatSkipped,
                out Dictionary<string, double> converted,
                out Dictionary<string, double> plausibleConverted,
                out int convertedInputUnknown);
            if (freeInputsCheatSkipped > 0)
                Diag(logMode, "harvest-free-inputs-cheat",
                    $"RouteAnalysis harvest: {freeInputsCheatSkipped.ToString(IC)} harvest window(s) or " +
                    $"boundary(ies) not credited source={source.RecordingId ?? "<none>"}: produced with " +
                    "Infinite propellant or Infinite electricity on (stock converters skip their inputs)");

            Dictionary<string, double> gains =
                ComputeFullRunGains(anchorLeg.RouteRunManifest, window);

            HarvestGainCheckResult result = EvaluateGainVerdict(
                source, logMode, lineage, anchorLeg, harvested, gains, firstWindow,
                loadedFromAnchor?.Invoke(anchorLeg), edgeSlack, freeInputsCheatSkipped);
            result.FreeInputsCheatSkipped = freeInputsCheatSkipped;
            result.PlausibleHarvestedManifest = plausible;
            result.ConvertedInputManifest = converted;
            result.PlausibleConvertedInputManifest = plausibleConverted;
            if (converted.Count > 0)
                Diag(logMode, "harvest-converted-input",
                    $"RouteAnalysis harvest: converted input source={source.RecordingId ?? "<none>"} " +
                    $"witnessed=[{FormatAmountsForLog(converted)}] plausible=[{FormatAmountsForLog(plausibleConverted)}]");
            if (convertedInputUnknown > 0)
                Diag(logMode, "harvest-converted-input-unknown",
                    $"RouteAnalysis harvest: {convertedInputUnknown.ToString(IC)} harvest window(s) made route " +
                    $"cargo with no converter input list source={source.RecordingId ?? "<none>"}: recorded before " +
                    "the list existed, so no converted input is charged for them");
            result.HarvestEdgeSlack = edgeSlack;
            result.HarvestCaps = ComputeHarvestCaps(harvested, plausible);
            if (result.HarvestCaps.Count > 0)
                Diag(logMode, "harvest-plausibility-cap",
                    $"RouteAnalysis harvest: plausibility cap applies source={source.RecordingId ?? "<none>"} " +
                    FormatCapsForLog(result.HarvestCaps));
            return result;
        }

        /// <summary>
        /// <c>caps=N Ore:recorded=..,cap=..</c> (InvariantCulture, R format) for the
        /// plausibility-cap log lines.
        /// </summary>
        internal static string FormatCapsForLog(List<HarvestCapEntry> caps)
        {
            var sb = new System.Text.StringBuilder();
            sb.Append("caps=").Append((caps?.Count ?? 0).ToString(IC));
            if (caps == null)
                return sb.ToString();
            for (int i = 0; i < caps.Count; i++)
            {
                sb.Append(' ').Append(caps[i].Resource)
                    .Append(":recorded=").Append(caps[i].Recorded.ToString("R", IC))
                    .Append(",cap=").Append(caps[i].Cap.ToString("R", IC));
            }
            return sb.ToString();
        }

        /// <summary>
        /// Limits a harvest-origin route's deliveries to the plausible harvest
        /// (HARVEST-ROUTE-PLAUSIBILITY-CAP), IN PLACE: the stops draw on one budget
        /// per resource in list order, and a resource whose share drops to
        /// <see cref="GainEpsilon"/> or less leaves that stop's manifest. Returns
        /// one entry per resource that was lowered (Recorded = the summed recorded
        /// delivery, Cap = the summed delivery after the clamp), ordinal order;
        /// empty when <paramref name="plausible"/> is null or nothing was lowered.
        /// </summary>
        internal static List<HarvestCapEntry> ClampDeliveriesToPlausibleHarvest(
            IList<Dictionary<string, double>> deliveries,
            Dictionary<string, double> plausible)
        {
            return ClampDeliveriesToPlausibleHarvest(deliveries, plausible, null);
        }

        /// <summary>
        /// <see cref="ClampDeliveriesToPlausibleHarvest(IList{Dictionary{string, double}}, Dictionary{string, double})"/>
        /// with the windows' edge slack (<see cref="HarvestGainCheckResult.HarvestEdgeSlack"/>):
        /// a resource lowered by no more than its slack is still lowered (the credit
        /// never exceeds the plausible harvest) but is not REPORTED as capped, since
        /// the excess is the frame of production the window edges could not witness,
        /// not a catch-up burst.
        /// </summary>
        internal static List<HarvestCapEntry> ClampDeliveriesToPlausibleHarvest(
            IList<Dictionary<string, double>> deliveries,
            Dictionary<string, double> plausible,
            Dictionary<string, double> edgeSlack)
        {
            var caps = new List<HarvestCapEntry>();
            if (deliveries == null || plausible == null)
                return caps;

            var budget = new Dictionary<string, double>(plausible, StringComparer.Ordinal);
            var recorded = new Dictionary<string, double>(StringComparer.Ordinal);
            var credited = new Dictionary<string, double>(StringComparer.Ordinal);
            for (int d = 0; d < deliveries.Count; d++)
            {
                Dictionary<string, double> delivery = deliveries[d];
                if (delivery == null)
                    continue;
                var names = new List<string>(delivery.Keys);
                names.Sort(StringComparer.Ordinal);
                for (int i = 0; i < names.Count; i++)
                {
                    string name = names[i];
                    double amount = delivery[name];
                    if (amount <= 0.0)
                        continue;
                    budget.TryGetValue(name, out double left);
                    double take = Math.Min(amount, Math.Max(0.0, left));
                    if (amount - take <= GainEpsilon)
                        take = amount; // within rounding of the budget: untouched
                    budget[name] = left - take;
                    AddTo(recorded, name, amount);
                    AddTo(credited, name, take);
                    if (take <= GainEpsilon)
                        delivery.Remove(name);
                    else if (take < amount)
                        delivery[name] = take;
                }
            }

            var resources = new List<string>(recorded.Keys);
            resources.Sort(StringComparer.Ordinal);
            for (int i = 0; i < resources.Count; i++)
            {
                credited.TryGetValue(resources[i], out double cap);
                double slack = 0.0;
                edgeSlack?.TryGetValue(resources[i], out slack);
                if (recorded[resources[i]] - cap > GainEpsilon + slack)
                    caps.Add(new HarvestCapEntry
                    {
                        Resource = resources[i],
                        Recorded = recorded[resources[i]],
                        Cap = cap
                    });
            }
            return caps;
        }

        /// <summary>
        /// The resources whose witnessed harvest exceeds the plausible harvest by
        /// more than <see cref="GainEpsilon"/>, in ordinal order. Empty (never
        /// null) when nothing was capped. Pure.
        /// </summary>
        internal static List<HarvestCapEntry> ComputeHarvestCaps(
            Dictionary<string, double> harvested,
            Dictionary<string, double> plausible)
        {
            var caps = new List<HarvestCapEntry>();
            if (harvested == null || plausible == null)
                return caps;
            var names = new List<string>(harvested.Keys);
            names.Sort(StringComparer.Ordinal);
            for (int i = 0; i < names.Count; i++)
            {
                double recorded = harvested[names[i]];
                plausible.TryGetValue(names[i], out double cap);
                if (recorded - cap > GainEpsilon)
                    caps.Add(new HarvestCapEntry { Resource = names[i], Recorded = recorded, Cap = cap });
            }
            return caps;
        }

        /// <summary>
        /// Resolves the harvest lineage: validation, lineage walk, presence gate,
        /// dock UT, arrival leg, arrival scope, and gain anchor. On a fall-back
        /// outcome returns false with the legacy result in <paramref name="fallback"/>;
        /// on success returns true with the resolved lineage state. Extracted verbatim
        /// from CheckTransportGains (no logic change).
        /// </summary>
        private static bool TryResolveHarvestLineage(
            RecordingTree tree,
            Recording source,
            RouteConnectionWindow window,
            RouteAnalysisLogMode logMode,
            out HarvestLineageResolution resolution,
            out HarvestGainCheckResult fallback)
        {
            resolution = default;

            if (source == null || window == null)
            {
                fallback = LegacyWithLog(logMode, "null-source-or-window", source);
                return false;
            }

            HashSet<uint> windowScope = ToScopeSet(window.TransportPartPersistentIds);
            if (windowScope == null || windowScope.Count == 0)
            {
                fallback = LegacyWithLog(logMode, "window-scope-missing", source);
                return false;
            }

            List<LineageLeg> lineage = CollectTransportLineage(
                tree, source, windowScope, out string lineageFallback);
            if (lineage == null)
            {
                fallback = LegacyWithLog(logMode, lineageFallback, source);
                return false;
            }

            // Presence gate (plan D6 + round-2 correction 5): EVERY lineage leg
            // must carry a COMPLETE manifest - start half non-null AND
            // EndCaptured. Absent (pre-M2), voided (BG transit / optimizer
            // split), and start-only (ForceStop) all degrade to legacy.
            for (int i = 0; i < lineage.Count; i++)
            {
                RouteRunCargoManifest m = lineage[i].Rec?.RouteRunManifest;
                if (m == null)
                {
                    fallback = LegacyWithLog(logMode,
                        $"manifest-missing leg={lineage[i].Rec?.RecordingId ?? "<none>"}", source);
                    return false;
                }
                if (!m.IsComplete)
                {
                    fallback = LegacyWithLog(logMode,
                        $"manifest-incomplete leg={lineage[i].Rec.RecordingId ?? "<none>"}", source);
                    return false;
                }
            }

            double dockUT = window.DockUT;
            if (double.IsNaN(dockUT) || double.IsInfinity(dockUT))
            {
                fallback = LegacyWithLog(logMode, "dock-ut-invalid", source);
                return false;
            }

            // Arrival leg: the latest lineage leg that starts STRICTLY before
            // the dock. The dock-merge child starts AT the dock (its
            // ExplicitStartUT is the merge UT), so it is excluded here - its
            // combined-stack start manifest must never become a gain baseline
            // or a bridge operand.
            int arrivalIdx = -1;
            for (int i = lineage.Count - 1; i >= 0; i--)
            {
                if (lineage[i].Rec.StartUT < dockUT)
                {
                    arrivalIdx = i;
                    break;
                }
            }
            if (arrivalIdx < 0)
            {
                fallback = LegacyWithLog(logMode, "no-pre-dock-leg", source);
                return false;
            }

            HashSet<uint> arrivalScope =
                ToScopeSet(lineage[arrivalIdx].Rec.RouteRunManifest.TransportPartPersistentIds);
            if (!ScopeCovers(arrivalScope, windowScope))
            {
                fallback = LegacyWithLog(logMode,
                    $"arrival-scope-mismatch leg={lineage[arrivalIdx].Rec.RecordingId ?? "<none>"}",
                    source);
                return false;
            }

            int anchorIdx = FindGainAnchorIndex(lineage, arrivalIdx, windowScope);
            Recording anchorLeg = lineage[anchorIdx].Rec;

            resolution = new HarvestLineageResolution
            {
                Lineage = lineage,
                AnchorIdx = anchorIdx,
                ArrivalIdx = arrivalIdx,
                AnchorLeg = anchorLeg,
                DockUT = dockUT,
            };
            fallback = default;
            return true;
        }

        /// <summary>
        /// Deterministic verdict: scan resource names in ordinal order and reject on
        /// the FIRST uncovered positive gain, else emit the covered diag and return
        /// Covered. Extracted from CheckTransportGains (no logic change).
        ///
        /// <para>M3 composition (plan D3 / item 7): <paramref name="loadedManifest"/>
        /// is the window's pickup LOAD term, folded into the COVERED totals so a
        /// pickup window is not false-rejected as an untracked gain. The returned
        /// HarvestedManifest stays harvest-only.</para>
        /// </summary>
        private static HarvestGainCheckResult EvaluateGainVerdict(
            Recording source,
            RouteAnalysisLogMode logMode,
            List<LineageLeg> lineage,
            Recording anchorLeg,
            Dictionary<string, double> harvested,
            Dictionary<string, double> gains,
            RouteHarvestWindow firstWindow,
            Dictionary<string, double> loadedManifest,
            Dictionary<string, double> edgeSlack,
            int freeInputsCheatSkipped)
        {
            // M3 composition (plan D3 / item 7): the covered totals are the
            // witnessed HARVEST plus the window's pickup LOAD term. A pickup
            // window legitimately raises dock transport above the anchor start;
            // crediting the loaded term here stops it from false-rejecting as an
            // untracked gain. covered is a verdict-only working dict; the
            // returned HarvestedManifest stays harvest-only (the D8 debit
            // reduction / refined undocked-start gate must not see the loaded
            // term as harvest).
            Dictionary<string, double> covered =
                new Dictionary<string, double>(harvested, StringComparer.Ordinal);
            if (loadedManifest != null)
            {
                foreach (KeyValuePair<string, double> kvp in loadedManifest)
                {
                    if (kvp.Value > 0.0)
                        AddTo(covered, kvp.Key, kvp.Value);
                }
            }

            // Deterministic verdict: scan resource names in ordinal order and
            // reject on the FIRST uncovered positive gain. Undefined names are
            // checked like any other (their covered total is 0 because the
            // window/bridge/load sums are admission-direction outputs - D2 fail
            // closed).
            //
            // HARVEST-WINDOW-EDGE-FRAME: a gain above the covered total by no more
            // than the windows' edge slack (one physics frame per edge at the
            // windows' own plausible rate) is the production the window manifests
            // could not witness, and passes. It is logged per resource; the slack
            // never enters the returned manifests.
            int edgeSlackUsed = 0;
            var names = new List<string>(gains.Keys);
            names.Sort(StringComparer.Ordinal);
            for (int i = 0; i < names.Count; i++)
            {
                string name = names[i];
                double gained = gains[name];
                if (gained <= GainEpsilon)
                    continue;

                covered.TryGetValue(name, out double coveredAmount);
                double slack = 0.0;
                edgeSlack?.TryGetValue(name, out slack);
                double uncovered = gained - coveredAmount;
                if (uncovered > GainEpsilon && uncovered <= GainEpsilon + slack)
                {
                    edgeSlackUsed++;
                    Diag(logMode, "harvest-gain-edge-slack",
                        $"RouteAnalysis harvest: gain within window edge slack source={source.RecordingId ?? "<none>"} " +
                        $"resource={name} gained={gained.ToString("R", IC)} " +
                        $"covered={coveredAmount.ToString("R", IC)} uncovered={uncovered.ToString("R", IC)} " +
                        $"edgeSlack={slack.ToString("R", IC)}");
                }
                if (uncovered > GainEpsilon + slack)
                {
                    harvested.TryGetValue(name, out double harvestedAmount);
                    return new HarvestGainCheckResult
                    {
                        Outcome = HarvestGainOutcome.UntrackedGain,
                        RejectResource = name,
                        RejectGained = gained,
                        RejectHarvested = harvestedAmount,
                        RejectDetail = FormatGainDetail(name, gained, harvestedAmount, freeInputsCheatSkipped),
                        HarvestedManifest = harvested,
                        AnchorLeg = anchorLeg,
                        FirstHarvestWindow = firstWindow
                    };
                }
            }

            double harvestedTotal = 0.0;
            foreach (double amount in harvested.Values)
                harvestedTotal += amount;
            Diag(logMode, "harvest-gain-covered",
                $"RouteAnalysis harvest: gains covered source={source.RecordingId ?? "<none>"} " +
                $"anchor={anchorLeg.RecordingId ?? "<none>"} lineage={lineage.Count} " +
                $"resources={harvested.Count} " +
                $"harvestedTotal={harvestedTotal.ToString("R", IC)} " +
                $"edgeSlackUsed={edgeSlackUsed.ToString(IC)}");

            return new HarvestGainCheckResult
            {
                Outcome = HarvestGainOutcome.Covered,
                HarvestedManifest = harvested,
                AnchorLeg = anchorLeg,
                FirstHarvestWindow = firstWindow
            };
        }

        /// <summary>
        /// Resolved lineage state handed from <see cref="TryResolveHarvestLineage"/>
        /// to the gain-compute and verdict phases of <see cref="CheckTransportGains"/>.
        /// </summary>
        private struct HarvestLineageResolution
        {
            public List<LineageLeg> Lineage;
            public int AnchorIdx;
            public int ArrivalIdx;
            public Recording AnchorLeg;
            public double DockUT;
        }

        /// <summary>
        /// The reject detail shape shown to the player, e.g.
        /// <c>"Ore: 120.0 gained, 100.0 harvested"</c> (InvariantCulture).
        /// </summary>
        internal static string FormatGainDetail(string name, double gained, double harvested)
        {
            return string.Format(IC, "{0}: {1:F1} gained, {2:F1} harvested",
                string.IsNullOrEmpty(name) ? "unknown" : name, gained, harvested);
        }

        /// <summary>The cheat note appended to a reject detail when a harvest was left uncredited.</summary>
        internal const string FreeInputsCheatDetailNote =
            "; harvest made with Infinite propellant or electricity on is not counted";

        /// <summary>
        /// <see cref="FormatGainDetail(string, double, double)"/>, plus
        /// <see cref="FreeInputsCheatDetailNote"/> when <paramref name="freeInputsCheatSkipped"/>
        /// windows or boundaries were left uncredited, so the reject says why the harvest
        /// reads short.
        /// </summary>
        internal static string FormatGainDetail(string name, double gained, double harvested, int freeInputsCheatSkipped)
        {
            string detail = FormatGainDetail(name, gained, harvested);
            return freeInputsCheatSkipped > 0 ? detail + FreeInputsCheatDetailNote : detail;
        }

        /// <summary>
        /// Walks parents from the window-carrying source recording to the
        /// root-most reachable leg. Returns the lineage OLDEST-FIRST (last
        /// element = <paramref name="source"/>), or null with a fallback
        /// reason when the walk cannot resolve unambiguously. Multi-parent
        /// merge points are told apart by <see cref="ResolveTransportParent"/>
        /// with <paramref name="windowScope"/>; an unresolved one falls back.
        /// </summary>
        internal static List<LineageLeg> CollectTransportLineage(
            RecordingTree tree,
            Recording source,
            HashSet<uint> windowScope,
            out string fallbackReason)
        {
            fallbackReason = null;
            var lineage = new List<LineageLeg>();
            var visited = new HashSet<string>(StringComparer.Ordinal);

            Dictionary<string, BranchPoint> bpById = null;
            if (tree?.BranchPoints != null)
            {
                bpById = new Dictionary<string, BranchPoint>(StringComparer.Ordinal);
                for (int i = 0; i < tree.BranchPoints.Count; i++)
                {
                    BranchPoint bp = tree.BranchPoints[i];
                    if (bp != null && !string.IsNullOrEmpty(bp.Id))
                        bpById[bp.Id] = bp;
                }
            }

            Recording current = source;
            while (true)
            {
                if (current == null)
                {
                    fallbackReason = "lineage-null-leg";
                    return null;
                }
                if (!string.IsNullOrEmpty(current.RecordingId)
                    && !visited.Add(current.RecordingId))
                {
                    fallbackReason = $"lineage-cycle leg={current.RecordingId}";
                    return null;
                }

                // Added without a seam first; once the parent link resolves,
                // the seam fields are stamped back onto THIS element (each
                // leg carries the seam to its OWN parent).
                lineage.Add(new LineageLeg { Rec = current, HasParentSeam = false });
                int currentIdx = lineage.Count - 1;

                // Resolve the parent link: branch point first, then the
                // chain-segment ParentRecordingId link (chain seams carry no
                // branch point).
                if (!string.IsNullOrEmpty(current.ParentBranchPointId))
                {
                    if (tree?.Recordings == null || bpById == null
                        || !bpById.TryGetValue(current.ParentBranchPointId, out BranchPoint bp)
                        || bp == null)
                    {
                        fallbackReason =
                            $"parent-bp-unresolvable leg={current.RecordingId ?? "<none>"}";
                        return null;
                    }

                    Recording parent = ResolveTransportParent(
                        tree, bp, windowScope, out string parentFallback);
                    if (parent == null)
                    {
                        fallbackReason = parentFallback;
                        return null;
                    }

                    lineage[currentIdx] = new LineageLeg
                    {
                        Rec = current,
                        HasParentSeam = true,
                        ChainSeam = false,
                        SeamType = bp.Type
                    };
                    current = parent;
                    continue;
                }

                if (!string.IsNullOrEmpty(current.ParentRecordingId))
                {
                    if (tree?.Recordings == null
                        || !tree.Recordings.TryGetValue(current.ParentRecordingId, out Recording chainParent)
                        || chainParent == null)
                    {
                        // A chain parent outside this tree (legacy chains span
                        // CommittedRecordings, not the tree) cannot be walked
                        // purely - degrade to legacy rather than guess.
                        fallbackReason =
                            $"chain-parent-unresolvable leg={current.RecordingId ?? "<none>"}";
                        return null;
                    }

                    lineage[currentIdx] = new LineageLeg
                    {
                        Rec = current,
                        HasParentSeam = true,
                        ChainSeam = true
                    };
                    current = chainParent;
                    continue;
                }

                // A later segment of a recording split carries neither link (the split
                // gives it no branch point and copies the first segment's own parent
                // link); its predecessor is the previous chain segment. A branch point
                // after the cut names the later segment, so without this step the walk
                // would stop there instead of reaching the vessel's earlier legs.
                Recording chainPredecessor = FindChainPredecessor(tree, current);
                if (chainPredecessor != null)
                {
                    lineage[currentIdx] = new LineageLeg
                    {
                        Rec = current,
                        HasParentSeam = true,
                        ChainSeam = true
                    };
                    current = chainPredecessor;
                    continue;
                }

                break; // root-most leg reached
            }

            lineage.Reverse(); // oldest-first
            return lineage;
        }

        /// <summary>
        /// The carrier line of a trimmed route (plan-route-loop-start-choice.md R2): the
        /// recording ids of the vessel that arrives at the route's last cargo window,
        /// walked back from <paramref name="lastWindowSource"/> the way
        /// <see cref="CollectTransportLineage"/> walks the transport the untrimmed harvest
        /// check credits (parent branch point, chain parent, chain predecessor; a branch
        /// point found by its child list when the recording names none; a merge with
        /// several parents takes the ship of <paramref name="windowScope"/>,
        /// <see cref="ResolveTransportParent"/>). Only harvest windows on this line are the
        /// transport's own mining: a separated stage, a depot's own leg after an undock
        /// and an in-tree station that docked are other vessels. Where a parent cannot
        /// be resolved (an ambiguous merge, a parent outside the tree, a cycle) the walk
        /// stops and keeps what it reached, so nothing past the break is credited (fails
        /// closed); <paramref name="stopReason"/> names the break, null when the walk
        /// reached the line's first leg. Pure.
        /// </summary>
        internal static HashSet<string> CollectCarrierLineIds(
            RecordingTree tree,
            Recording lastWindowSource,
            HashSet<uint> windowScope,
            out string stopReason)
        {
            stopReason = null;
            var ids = new HashSet<string>(StringComparer.Ordinal);
            if (tree?.Recordings == null || lastWindowSource == null)
            {
                stopReason = "no-source";
                return ids;
            }

            var bpById = new Dictionary<string, BranchPoint>(StringComparer.Ordinal);
            if (tree.BranchPoints != null)
            {
                for (int i = 0; i < tree.BranchPoints.Count; i++)
                {
                    BranchPoint bp = tree.BranchPoints[i];
                    if (bp != null && !string.IsNullOrEmpty(bp.Id))
                        bpById[bp.Id] = bp;
                }
            }

            Recording current = lastWindowSource;
            while (current != null)
            {
                if (string.IsNullOrEmpty(current.RecordingId))
                {
                    stopReason = "leg-without-id";
                    break;
                }
                if (!ids.Add(current.RecordingId))
                {
                    stopReason = $"lineage-cycle leg={current.RecordingId}";
                    break;
                }

                BranchPoint parentBp = null;
                if (!string.IsNullOrEmpty(current.ParentBranchPointId))
                {
                    if (!bpById.TryGetValue(current.ParentBranchPointId, out parentBp) || parentBp == null)
                    {
                        stopReason = $"parent-bp-unresolvable leg={current.RecordingId}";
                        break;
                    }
                }
                else if (!string.IsNullOrEmpty(current.ParentRecordingId))
                {
                    if (!tree.Recordings.TryGetValue(current.ParentRecordingId, out Recording chainParent)
                        || chainParent == null)
                    {
                        stopReason = $"chain-parent-unresolvable leg={current.RecordingId}";
                        break;
                    }
                    current = chainParent;
                    continue;
                }
                else
                {
                    Recording predecessor = FindChainPredecessor(tree, current);
                    if (predecessor != null)
                    {
                        current = predecessor;
                        continue;
                    }
                    parentBp = FindBranchPointByChild(tree, current.RecordingId);
                    if (parentBp == null)
                        break; // the line's first leg
                }

                Recording parent = ResolveTransportParent(tree, parentBp, windowScope, out string parentFallback);
                if (parent == null)
                {
                    stopReason = parentFallback;
                    break;
                }
                current = parent;
            }
            return ids;
        }

        // The first branch point that lists recordingId as a child; null when none.
        internal static BranchPoint FindBranchPointByChild(RecordingTree tree, string recordingId)
        {
            if (tree?.BranchPoints == null || string.IsNullOrEmpty(recordingId))
                return null;
            for (int i = 0; i < tree.BranchPoints.Count; i++)
            {
                BranchPoint bp = tree.BranchPoints[i];
                if (bp?.ChildRecordingIds != null && bp.ChildRecordingIds.Contains(recordingId))
                    return bp;
            }
            return null;
        }

        // The single recording in the tree that precedes this one in its split chain
        // (same ChainId and ChainBranch, the previous chain index); null when none or ambiguous.
        internal static Recording FindChainPredecessor(RecordingTree tree, Recording rec)
        {
            if (tree?.Recordings == null || rec == null
                || string.IsNullOrEmpty(rec.ChainId) || rec.ChainIndex <= 0)
                return null;
            Recording found = null;
            int previousIdx = RecordingChainQueries.PreviousChainIndexBefore(rec, tree.Recordings);
            foreach (Recording candidate in tree.Recordings.Values)
            {
                if (candidate == null || ReferenceEquals(candidate, rec)) continue;
                if (!string.Equals(candidate.ChainId, rec.ChainId, StringComparison.Ordinal)
                    || candidate.ChainBranch != rec.ChainBranch
                    || candidate.ChainIndex != previousIdx)
                    continue;
                if (found != null) return null;
                found = candidate;
            }
            return found;
        }

        /// <summary>
        /// The parent of <paramref name="bp"/> that is the ship of <paramref name="windowScope"/>
        /// (the transport's part ids). A single parent is the ship. At a merge of several a kerbal
        /// on EVA is never the ship; the ship is the one left, else the one parent whose run
        /// manifest shares a part with the scope, else, when no manifest does (the optimizer voids
        /// it at every cut and a background leg may carry none), the one parent whose recorded
        /// parts do (<see cref="PartsOfMergeParent"/>). Several matches (two ships of one craft
        /// file, a part that changed ships) or a parent whose parts are not known leave it
        /// unresolved: null, with <paramref name="fallbackReason"/>. Never the larger overlap:
        /// part ids are baked into the craft file, not launch-unique.
        /// </summary>
        internal static Recording ResolveTransportParent(
            RecordingTree tree,
            BranchPoint bp,
            HashSet<uint> windowScope,
            out string fallbackReason)
        {
            fallbackReason = null;
            var parents = new List<Recording>();
            if (bp.ParentRecordingIds != null)
            {
                for (int i = 0; i < bp.ParentRecordingIds.Count; i++)
                {
                    string pid = bp.ParentRecordingIds[i];
                    if (string.IsNullOrEmpty(pid))
                        continue;
                    if (tree.Recordings.TryGetValue(pid, out Recording rec) && rec != null)
                        parents.Add(rec);
                }
            }

            if (parents.Count == 0)
            {
                fallbackReason = $"parent-missing bp={bp.Id ?? "<none>"}";
                return null;
            }
            if (parents.Count == 1)
                return parents[0];

            List<Recording> ships = parents.FindAll(p => string.IsNullOrEmpty(p.EvaCrewName));
            if (ships.Count == 1)
                return ships[0];

            Recording match = SingleOverlap(ships, windowScope,
                p => p.RouteRunManifest?.TransportPartPersistentIds, out int overlapping, out _);
            if (overlapping == 1)
                return match;

            int byParts = 0;
            int unknownParts = 0;
            if (overlapping == 0)
            {
                match = SingleOverlap(ships, windowScope, PartsOfMergeParent, out byParts, out unknownParts);
                if (byParts == 1 && unknownParts == 0)
                {
                    ParsekLog.VerboseRateLimited("Route", "merge-parent-by-parts|" + bp.Id,
                        $"RouteAnalysis merge parent told by its recorded parts bp={bp.Id ?? "<none>"} " +
                        $"type={bp.Type} parents={parents.Count.ToString(IC)} ship={match.RecordingId}");
                    return match;
                }
            }

            fallbackReason =
                $"ambiguous-merge-parents bp={bp.Id ?? "<none>"} overlapping={overlapping.ToString(IC)} " +
                $"byParts={byParts.ToString(IC)} unknownParts={unknownParts.ToString(IC)}";
            return null;
        }

        // The last parent whose part list shares a part with the scope, how many do, and how many
        // have no list.
        private static Recording SingleOverlap(
            List<Recording> parents, HashSet<uint> windowScope, Func<Recording, List<uint>> partsOf,
            out int overlapping, out int unknown)
        {
            Recording match = null;
            overlapping = 0;
            unknown = 0;
            for (int i = 0; i < parents.Count; i++)
            {
                HashSet<uint> parts = ToScopeSet(partsOf(parents[i]));
                if (parts == null || parts.Count == 0)
                    unknown++;
                else if (ScopeOverlaps(parts, windowScope))
                {
                    overlapping++;
                    match = parents[i];
                }
            }
            return match;
        }

        /// <summary>
        /// The parts of a vessel as it went into a merge: its spawn snapshot (taken at the split
        /// its leg began with, renewed at a breakup), else its ghost snapshot (the leg's start,
        /// so the same parts and any it dropped on the way, which can only add a match and close
        /// the walk). Empty when it has neither, which the caller reads as not known.
        /// </summary>
        private static List<uint> PartsOfMergeParent(Recording parent)
        {
            List<uint> parts = VesselSnapshotOps.CollectPartPersistentIds(parent.VesselSnapshot);
            return parts.Count > 0
                ? parts
                : VesselSnapshotOps.CollectPartPersistentIds(parent.GhostVisualSnapshot);
        }

        /// <summary>
        /// Backward anchor walk (plan D6 / round-2 correction 2). Starts at
        /// the arrival leg and extends earlier across a seam only while the
        /// earlier leg's scope MATCHES the window scope, or is a SUPERSET and
        /// the seam is a chain/continuation boundary. Never across
        /// Undock/Dock/Board (vessel-composition changes) except the grab and
        /// release of a structural grapple hold
        /// (<see cref="IsStructuralGrappleSeam"/>), never across
        /// Launch/Terminal (new-flight boundaries; craft-baked pids would
        /// otherwise extend into a previous launch of the same craft).
        /// </summary>
        internal static int FindGainAnchorIndex(
            List<LineageLeg> lineage,
            int arrivalIdx,
            HashSet<uint> windowScope)
        {
            int anchorIdx = arrivalIdx;
            bool releaseCrossed = false;
            while (anchorIdx > 0)
            {
                LineageLeg child = lineage[anchorIdx];
                if (!child.HasParentSeam)
                    break;

                bool seamIsChainOrContinuation = child.ChainSeam
                    || child.SeamType == BranchPointType.VesselSwitchContinuation;
                HashSet<uint> earlierScope = ToScopeSet(
                    lineage[anchorIdx - 1].Rec?.RouteRunManifest?.TransportPartPersistentIds);

                // A structural grapple hold (grab -> drill -> release) is not a
                // composition change of the transport: the held leg's scope is the
                // transport plus exactly the grabbed object's parts, so the walk
                // crosses the release (Undock into a held leg) and then that hold's
                // grab (Dock out of the held leg onto the bare transport). Ore drilled
                // while the rock was held then counts as harvest instead of riding
                // into the anchor's start manifest unwitnessed. A grab is crossed
                // only after its release: a transport that never let go arrives
                // holding the object, and its anchor stays on the hold.
                if (!child.ChainSeam
                    && IsStructuralGrappleSeam(lineage, anchorIdx, earlierScope, windowScope, releaseCrossed))
                {
                    releaseCrossed = child.SeamType == BranchPointType.Undock;
                    anchorIdx--;
                    continue;
                }

                bool seamBlocksExtension = !child.ChainSeam
                    && (child.SeamType == BranchPointType.Undock
                        || child.SeamType == BranchPointType.Dock
                        || child.SeamType == BranchPointType.Board
                        || child.SeamType == BranchPointType.Launch
                        || child.SeamType == BranchPointType.Terminal);
                if (seamBlocksExtension)
                    break;

                if (ScopeEquals(earlierScope, windowScope))
                {
                    anchorIdx--;
                    continue;
                }
                if (seamIsChainOrContinuation && ScopeCovers(earlierScope, windowScope))
                {
                    anchorIdx--;
                    continue;
                }
                break;
            }
            return anchorIdx;
        }

        /// <summary>
        /// True when the parent seam of <c>lineage[childIdx]</c> enters or leaves a
        /// structural grapple hold of the transport: an Undock whose earlier leg is
        /// the hold and whose child is the bare transport (only when the hold's own
        /// Dock is crossable too, so the walk crosses both or neither), or, once that release was
        /// crossed (<paramref name="releaseCrossed"/>), a Dock whose child is the
        /// hold and whose earlier leg is the bare transport. A hold is a leg
        /// whose run-manifest scope is the window scope plus exactly the endpoint
        /// parts of one of its own Grapple connection windows whose endpoint holds
        /// no resource storage at either corner, so the composition change is a
        /// grabbed rock alone (a vessel with tanks keeps the old anchor).
        /// </summary>
        internal static bool IsStructuralGrappleSeam(
            List<LineageLeg> lineage,
            int childIdx,
            HashSet<uint> earlierScope,
            HashSet<uint> windowScope,
            bool releaseCrossed)
        {
            if (lineage == null || childIdx <= 0 || childIdx >= lineage.Count)
                return false;
            LineageLeg child = lineage[childIdx];
            if (!child.HasParentSeam || child.ChainSeam)
                return false;
            HashSet<uint> childScope = ToScopeSet(child.Rec?.RouteRunManifest?.TransportPartPersistentIds);
            if (child.SeamType == BranchPointType.Undock)
            {
                // The release is crossed only together with the hold's own grab: an
                // anchor left on the hold would take the grabbed object's tanks as
                // baseline and could mask a gain the post-release anchor catches.
                if (childIdx < 2)
                    return false;
                LineageLeg hold = lineage[childIdx - 1];
                HashSet<uint> preGrabScope = ToScopeSet(
                    lineage[childIdx - 2].Rec?.RouteRunManifest?.TransportPartPersistentIds);
                return ScopeEquals(childScope, windowScope)
                    && hold.HasParentSeam && !hold.ChainSeam
                    && hold.SeamType == BranchPointType.Dock
                    && ScopeEquals(preGrabScope, windowScope)
                    && IsStructuralGrappleHold(hold.Rec, earlierScope, windowScope);
            }
            if (child.SeamType == BranchPointType.Dock)
                return releaseCrossed
                    && ScopeEquals(earlierScope, windowScope)
                    && IsStructuralGrappleHold(child.Rec, childScope, windowScope);
            return false;
        }

        private static bool IsStructuralGrappleHold(
            Recording held,
            HashSet<uint> heldScope,
            HashSet<uint> windowScope)
        {
            if (held?.RouteConnectionWindows == null
                || !ScopeCovers(heldScope, windowScope)
                || heldScope.Count <= windowScope.Count)
                return false;
            var extra = new HashSet<uint>(heldScope);
            extra.ExceptWith(windowScope);
            for (int i = 0; i < held.RouteConnectionWindows.Count; i++)
            {
                RouteConnectionWindow w = held.RouteConnectionWindows[i];
                if (w == null || w.TransferKind != RouteConnectionKind.Grapple)
                    continue;
                // Only an object with no resource storage (an asteroid or comet:
                // stock rocks carry no PartResources). A grabbed vessel with tanks
                // (a derelict, a producing colony) keeps the old anchor, or its own
                // converters' output on the hold leg would read as transport harvest.
                if (HasResourceStorage(w.DockEndpointResources)
                    || HasResourceStorage(w.UndockEndpointResources))
                    continue;
                HashSet<uint> endpoint = ToScopeSet(w.EndpointPartPersistentIds);
                if (endpoint != null && endpoint.Count > 0 && extra.SetEquals(endpoint))
                    return true;
            }
            return false;
        }

        internal static bool HasResourceStorage(Dictionary<string, ResourceAmount> resources)
        {
            if (resources == null)
                return false;
            foreach (KeyValuePair<string, ResourceAmount> kvp in resources)
            {
                if (kvp.Value.amount > GainEpsilon || kvp.Value.maxAmount > GainEpsilon)
                    return true;
            }
            return false;
        }

        /// <summary>
        /// Per-resource full-run gain: <c>max(0, dock - anchorStart)</c> over
        /// the union of dock-manifest and anchor-start names, skipping the
        /// always-ignored environmental resources (EC/IntakeAir). Undefined
        /// names stay IN (rejection direction - they must fail closed).
        /// </summary>
        internal static Dictionary<string, double> ComputeFullRunGains(
            RouteRunCargoManifest anchorManifest,
            RouteConnectionWindow window)
        {
            var gains = new Dictionary<string, double>(StringComparer.Ordinal);
            if (window == null)
                return gains;

            var names = new HashSet<string>(StringComparer.Ordinal);
            AddNames(names, window.DockTransportResources);
            AddNames(names, anchorManifest?.StartTransportResources);

            foreach (string name in names)
            {
                if (ResourceTransferability.IsAlwaysIgnored(name))
                    continue;

                double dock = GetAmount(window.DockTransportResources, name);
                double start = GetAmount(anchorManifest?.StartTransportResources, name);
                double gain = dock - start;
                gains[name] = gain > 0.0 ? gain : 0.0;
            }

            return gains;
        }

        /// <summary>
        /// Witnessed harvested totals over the checked span: positive window
        /// deltas (routable names only, via
        /// <see cref="RouteHarvestCapture.ComputeWindowHarvestedManifest"/>)
        /// for windows with <c>anchorStartUT &lt;= StartUT &lt;= dockUT</c>,
        /// plus the D5 bridged boundary deltas between consecutive in-span
        /// legs. Also surfaces the earliest in-span window (D7 endpoint).
        /// <para><paramref name="plausible"/>: the PLAUSIBLE totals over the same
        /// windows and bridges (HARVEST-ROUTE-PLAUSIBILITY-CAP): each window is
        /// limited to its converters' rate x its own duration
        /// (<see cref="RouteHarvestCapture.ComputeWindowPlausibleHarvest"/>), and
        /// each bridged boundary delta to the boundary window's rate x the UT gap
        /// between the two legs (a catch-up burst across a zero-length seam
        /// limits to 0). A window or boundary without rate data stays uncapped.</para>
        /// <para><paramref name="edgeSlack"/>: the windows' summed edge slack
        /// (HARVEST-WINDOW-EDGE-FRAME, <see cref="RouteHarvestCapture.ComputeWindowEdgeSlack"/>)
        /// over the same in-span windows. Bridges add none: a bridge credits the
        /// whole boundary delta already.</para>
        /// <para>The totals leave out every in-span window marked
        /// <see cref="RouteHarvestWindow.FreeInputsCheat"/> and every bridged boundary
        /// whose qualifying window is so marked (stock's converters produced there from
        /// inputs that were not drained, todo CHEAT-INFINITE-PROPELLANT-SUPPLY-ROUTE):
        /// no harvest, plausible or edge-slack credit, and such a window is never the
        /// first window. <paramref name="freeInputsCheatSkipped"/> counts them.</para>
        /// <para>Over the same windows and bridges it also sums the input the converters
        /// turned into route cargo: <paramref name="converted"/> witnessed and
        /// <paramref name="plausibleConverted"/> scaled by each window's (bridge's)
        /// plausible share of its output
        /// (<see cref="RouteHarvestCapture.ComputeWindowConvertedInputs"/>): only losses
        /// of the inputs of converters that make a routable output, so a fuel cell's
        /// propellant is never converted input. <paramref name="convertedInputUnknown"/>
        /// counts the in-span windows that made route cargo with no converter input
        /// list (recorded before it existed); they charge nothing.</para>
        /// </summary>
        internal static Dictionary<string, double> ComputeHarvestedTotals(
            List<LineageLeg> lineage,
            int anchorIdx,
            int arrivalIdx,
            double anchorStartUT,
            double dockUT,
            out RouteHarvestWindow firstWindow,
            out Dictionary<string, double> plausible,
            out Dictionary<string, double> edgeSlack,
            out int freeInputsCheatSkipped,
            out Dictionary<string, double> converted,
            out Dictionary<string, double> plausibleConverted,
            out int convertedInputUnknown)
        {
            freeInputsCheatSkipped = 0;
            convertedInputUnknown = 0;
            converted = new Dictionary<string, double>(StringComparer.Ordinal);
            plausibleConverted = new Dictionary<string, double>(StringComparer.Ordinal);
            var harvested = new Dictionary<string, double>(StringComparer.Ordinal);
            plausible = new Dictionary<string, double>(StringComparer.Ordinal);
            edgeSlack = new Dictionary<string, double>(StringComparer.Ordinal);
            firstWindow = null;

            // Window deltas. Windows live on lineage legs; the span filter is
            // by window StartUT, so pre-anchor windows (drilling while docked
            // at the origin - an M3 limitation) and post-dock windows
            // (drilling while docked at the destination) never inflate the
            // total. The leg scan stops AT the arrival leg: the span bound is
            // inclusive (<= dockUT), so a dock-merge child's window opened at
            // exactly DockUT (reachable via the mergeUT Planetarium fallback +
            // a same-frame birth) would otherwise credit post-dock
            // combined-stack production as harvested.
            for (int i = 0; i <= arrivalIdx; i++)
            {
                List<RouteHarvestWindow> windows = lineage[i].Rec?.RouteHarvestWindows;
                if (windows == null)
                    continue;

                for (int w = 0; w < windows.Count; w++)
                {
                    RouteHarvestWindow hw = windows[w];
                    if (hw == null || double.IsNaN(hw.StartUT))
                        continue;
                    if (hw.StartUT < anchorStartUT || hw.StartUT > dockUT)
                        continue;
                    if (hw.FreeInputsCheat)
                    {
                        freeInputsCheatSkipped++;
                        continue;
                    }

                    if (firstWindow == null || hw.StartUT < firstWindow.StartUT)
                        firstWindow = hw;

                    Dictionary<string, double> windowHarvest =
                        RouteHarvestCapture.ComputeWindowHarvestedManifest(hw);
                    foreach (KeyValuePair<string, double> kvp in windowHarvest)
                        AddTo(harvested, kvp.Key, kvp.Value);
                    Dictionary<string, double> windowPlausible =
                        RouteHarvestCapture.ComputeWindowPlausibleHarvest(hw);
                    foreach (KeyValuePair<string, double> kvp in windowPlausible)
                        AddTo(plausible, kvp.Key, kvp.Value);
                    foreach (KeyValuePair<string, double> kvp in RouteHarvestCapture.ComputeWindowEdgeSlack(hw))
                        AddTo(edgeSlack, kvp.Key, kvp.Value);
                    AddAllTo(converted, RouteHarvestCapture.ComputeWindowConvertedInputs(hw, plausible: false));
                    AddAllTo(plausibleConverted, RouteHarvestCapture.ComputeWindowConvertedInputs(hw, plausible: true));
                    if (RouteHarvestCapture.IsConvertedInputUnknown(hw))
                        convertedInputUnknown++;
                }

                List<BridgedHarvestGain> resumed = CollectResumedWindowGains(
                    windows, anchorStartUT, dockUT);
                for (int g = 0; g < resumed.Count; g++)
                {
                    AddAllTo(harvested, resumed[g].Witnessed);
                    AddAllTo(plausible, resumed[g].Plausible);
                    AddAllTo(converted, resumed[g].Converted);
                    AddAllTo(plausibleConverted, resumed[g].PlausibleConverted);
                }
            }

            // Bridged boundary deltas (plan D5, review BLOCKER 1 scope): only
            // seams strictly inside the anchor..arrival span - the dock seam
            // (arrival -> merge child) is never iterated, so the merge child's
            // combined-stack start manifest is never an operand.
            for (int i = anchorIdx; i < arrivalIdx; i++)
            {
                Recording legN = lineage[i].Rec;
                Recording legN1 = lineage[i + 1].Rec;
                RouteRunCargoManifest mN = legN?.RouteRunManifest;
                RouteRunCargoManifest mN1 = legN1?.RouteRunManifest;
                if (mN == null || mN1 == null)
                    continue;

                // (a) seam strictly before the dock.
                if (!(legN1.StartUT < dockUT))
                    continue;

                // (b) the later leg is the same transport (BridgeScopesMatch; a
                // merge/board seam with differing scopes is unbridgeable and
                // any positive delta there stays unaccounted - fails closed).
                bool chainOrContinuation = lineage[i + 1].ChainSeam
                    || lineage[i + 1].SeamType == BranchPointType.VesselSwitchContinuation;
                if (!BridgeScopesMatch(mN, mN1, chainOrContinuation))
                    continue;

                // (c) a converter was witnessed active at the boundary.
                if (!WindowOpenAtBoundary(legN, legN1))
                    continue;

                // (d) the boundary's qualifying window was not produced under the
                // free-inputs cheat.
                if (BoundaryWindowFreeInputsCheat(legN, legN1))
                {
                    freeInputsCheatSkipped++;
                    continue;
                }

                // Positive deltas, routable names only (admission direction:
                // an undefined-name boundary delta must NOT count as
                // harvested).
                BridgedHarvestGain bridge = TryBridge(legN, legN1, chainOrContinuation);
                if (bridge == null)
                    continue;
                AddAllTo(harvested, bridge.Witnessed);
                AddAllTo(plausible, bridge.Plausible);
                AddAllTo(converted, bridge.Converted);
                AddAllTo(plausibleConverted, bridge.PlausibleConverted);
            }

            return harvested;
        }

        /// <summary>One D5 bridged boundary gain (plan D5) found for a mining-site start.</summary>
        internal sealed class BridgedHarvestGain
        {
            /// <summary>Where the gain lands: the later leg's StartUT.</summary>
            public double BoundaryUT;
            /// <summary>Where the gap it was made in began: the earlier leg's end.</summary>
            public double GapStartUT;
            public Dictionary<string, double> Witnessed;
            public Dictionary<string, double> Plausible;
            /// <summary>The input the converters used across the seam to make <see cref="Witnessed"/>.</summary>
            public Dictionary<string, double> Converted;
            /// <summary><see cref="Converted"/> scaled by the bridge's plausible share of what it made.</summary>
            public Dictionary<string, double> PlausibleConverted;
        }

        /// <summary>
        /// The D5 bridged boundary gains of a mining-site start
        /// (plan-route-loop-start-choice.md 2.4): every seam leg N -> N+1 (a chain
        /// seam, or the branch point leg N+1 starts at, which is what a switch to
        /// another ship and back leaves) where both legs are on
        /// <paramref name="carrierLine"/> (the transport's own
        /// line, <see cref="CollectCarrierLineIds"/>, so a seam of another vessel never
        /// credits the transport), the seam lies
        /// at or after <paramref name="fromUT"/> (leg N ended at or after it, so
        /// both legs' sides of the seam are inside the loop), both legs carry a
        /// run manifest of the same transport (leg N's with its end read), a converter was
        /// open at the boundary and its window was not under the free-inputs cheat. The same
        /// gates as <see cref="ComputeHarvestedTotals"/>; an optimizer-cut piece
        /// carries no run manifest, so a cut seam never bridges (the split keeps
        /// a straddling window whole on the first half instead). Pure.
        /// </summary>
        internal static List<BridgedHarvestGain> CollectBridgedHarvestGains(
            RecordingTree tree, HashSet<string> carrierLine, double fromUT)
        {
            var gains = new List<BridgedHarvestGain>();
            if (tree?.Recordings == null || carrierLine == null || carrierLine.Count == 0)
                return gains;

            var ids = new List<string>(carrierLine);
            ids.Sort(StringComparer.Ordinal);
            for (int r = 0; r < ids.Count; r++)
            {
                if (!tree.Recordings.TryGetValue(ids[r], out Recording legN1) || legN1 == null)
                    continue;
                Recording legN = PreviousLegOnLine(tree, carrierLine, legN1, out bool chainOrContinuation);
                if (legN == null || legN.EndUT < fromUT)
                    continue;
                BridgedHarvestGain gain = TryBridge(legN, legN1, chainOrContinuation);
                if (gain != null)
                    gains.Add(gain);
            }
            return gains;
        }

        // The leg of the line that leg ends and this one goes on from, over the links
        // CollectCarrierLineIds walks; null when it is off the line or not the only one there.
        private static Recording PreviousLegOnLine(
            RecordingTree tree, HashSet<string> carrierLine, Recording leg, out bool chainOrContinuation)
        {
            chainOrContinuation = true;
            Recording predecessor = FindChainPredecessor(tree, leg);
            if (predecessor != null)
                return carrierLine.Contains(predecessor.RecordingId ?? string.Empty) ? predecessor : null;

            BranchPoint bp = (string.IsNullOrEmpty(leg.ParentBranchPointId)
                    ? null
                    : tree.BranchPoints?.Find(b => b != null && b.Id == leg.ParentBranchPointId))
                ?? FindBranchPointByChild(tree, leg.RecordingId);
            if (bp == null)
            {
                return !string.IsNullOrEmpty(leg.ParentRecordingId) && carrierLine.Contains(leg.ParentRecordingId)
                    && tree.Recordings.TryGetValue(leg.ParentRecordingId, out Recording chainParent)
                    ? chainParent
                    : null;
            }
            chainOrContinuation = bp.Type == BranchPointType.VesselSwitchContinuation;
            List<string> onLine = bp.ParentRecordingIds?.FindAll(id => id != null && carrierLine.Contains(id));
            return onLine != null && onLine.Count == 1 && tree.Recordings.TryGetValue(onLine[0], out Recording parent)
                ? parent
                : null;
        }

        /// <summary>
        /// The gains made INSIDE one recording between a window closed by a recorder's stop and
        /// the next one, opened by the start of the recorder that resumed the recording (a
        /// quickload, a resume in place): the converters ran on, and the seconds between the two
        /// recorders belong to neither window. The two windows' own manifests are the operands
        /// (one recording is one composition), limited like a D5 bridge to the converters' rate
        /// over the gap. Windows under the free-inputs cheat, and a second window that opens
        /// before the first one's end, bridge nothing. Pure.
        /// </summary>
        internal static List<BridgedHarvestGain> CollectResumedWindowGains(
            List<RouteHarvestWindow> windows, double fromUT, double toUT)
        {
            var gains = new List<BridgedHarvestGain>();
            if (windows == null || windows.Count < 2)
                return gains;
            var ordered = new List<RouteHarvestWindow>();
            for (int i = 0; i < windows.Count; i++)
            {
                RouteHarvestWindow w = windows[i];
                if (w != null && !double.IsNaN(w.StartUT) && w.StartUT >= fromUT && w.StartUT <= toUT)
                    ordered.Add(w);
            }
            ordered.Sort((a, b) => a.StartUT.CompareTo(b.StartUT));
            for (int i = 1; i < ordered.Count; i++)
            {
                RouteHarvestWindow before = ordered[i - 1];
                RouteHarvestWindow after = ordered[i];
                if (!before.ClosedAtRecordingStop || !after.OpenedAtRecordingStart
                    || before.FreeInputsCheat || after.FreeInputsCheat
                    || !(after.StartUT >= before.EndUT))
                    continue;
                BridgedHarvestGain gain = BuildBridgedGain(
                    before.EndTransportResources, after.StartTransportResources,
                    before.EndUT, after.StartUT,
                    RouteHarvestCapture.MergePlausibleRates(before.PlausibleRates, after.PlausibleRates),
                    RouteHarvestCapture.MergeConverterInputs(before.ConverterInputs, after.ConverterInputs));
                if (gain != null)
                    gains.Add(gain);
            }
            return gains;
        }

        // The transports of two legs a bridge may join: the same parts or, across a chain or
        // switch-continuation seam, fewer in the later leg, the rule the anchor walk crosses
        // such a seam by (FindGainAnchorIndex). A manifest's scope is the parts at the leg's
        // start, and a stage dropped later starts no new leg, so a launched ship's first leg
        // names parts it no longer has. What the earlier leg ended with is read over all of
        // them, so a part lost at the seam lowers the gain and never makes one.
        private static bool BridgeScopesMatch(
            RouteRunCargoManifest earlier, RouteRunCargoManifest later, bool seamIsChainOrContinuation)
        {
            HashSet<uint> earlierScope = ToScopeSet(earlier.TransportPartPersistentIds);
            HashSet<uint> laterScope = ToScopeSet(later.TransportPartPersistentIds);
            return ScopeEquals(earlierScope, laterScope)
                || (seamIsChainOrContinuation && ScopeCovers(earlierScope, laterScope));
        }

        /// <summary>
        /// Stock converters catch up the time a ship was not simulated in the first frames
        /// after it loads, so what they made between two legs lands either before the later
        /// leg's first tank reading (the bridge) or just after it, inside the window that
        /// leg's recorder opened at its start. That window's own limit, rate x its duration,
        /// leaves the second case out although the gap is mission time like any other: its
        /// excess is credited up to what the bridge left of rate x gap. A window under the
        /// free-inputs cheat, without rates or opened later gets nothing.
        /// </summary>
        private static void CreditGapToResumedWindow(
            RouteHarvestWindow first,
            BridgedHarvestGain bridge,
            Dictionary<string, double> gapRates,
            double gapSeconds,
            Dictionary<string, double> plausible,
            Dictionary<string, double> plausibleConverted)
        {
            if (first == null || !first.OpenedAtRecordingStart || first.FreeInputsCheat
                || first.PlausibleRates == null)
                return;
            Dictionary<string, double> made = RouteHarvestCapture.ComputeWindowHarvestedManifest(first);
            Dictionary<string, double> own = RouteHarvestCapture.ComputeWindowPlausibleHarvest(first);
            var extra = new Dictionary<string, double>(StringComparer.Ordinal);
            foreach (KeyValuePair<string, double> kvp in made)
            {
                own.TryGetValue(kvp.Key, out double credited);
                double left = RouteHarvestCapture.ComputePlausibleLimit(gapRates, kvp.Key, gapSeconds);
                if (bridge != null && bridge.Plausible.TryGetValue(kvp.Key, out double bridged))
                    left -= bridged;
                double add = Math.Min(kvp.Value - credited, left);
                if (add > 0.0)
                    extra[kvp.Key] = add;
            }
            if (extra.Count == 0)
                return;
            AddAllTo(plausible, extra);
            AddAllTo(plausibleConverted, RouteHarvestCapture.ComputeConvertedInputs(
                first.StartTransportResources, first.EndTransportResources, made,
                RouteHarvestCapture.PlausibleShare(made, extra), first.ConverterInputs));
        }

        /// <summary>
        /// What the converters made between two legs, as a bridge: the rise between leg N's
        /// last tank reading and leg N+1's first one, plus what stock's catch-up put into leg
        /// N+1's first window (<see cref="CreditGapToResumedWindow"/>; plausible only, that
        /// window's own manifests witness it). Leg N's manifest must have its end: without one
        /// everything aboard at leg N+1's start would read as made in between. Null when the
        /// gates of a bridge are not met or nothing was made.
        /// </summary>
        private static BridgedHarvestGain TryBridge(Recording legN, Recording legN1, bool chainOrContinuation)
        {
            RouteRunCargoManifest mN = legN.RouteRunManifest;
            RouteRunCargoManifest mN1 = legN1.RouteRunManifest;
            if (mN == null || !mN.IsComplete || mN1 == null || mN1.StartTransportResources == null)
                return null;
            if (!BridgeScopesMatch(mN, mN1, chainOrContinuation))
                return null;
            if (!WindowOpenAtBoundary(legN, legN1) || BoundaryWindowFreeInputsCheat(legN, legN1))
                return null;

            double gapSeconds = legN1.StartUT - legN.EndUT;
            Dictionary<string, double> rates = BoundaryPlausibleRates(legN, legN1);
            BridgedHarvestGain gain = BuildBridgedGain(
                mN.EndTransportResources, mN1.StartTransportResources,
                legN.EndUT, legN1.StartUT, rates, BoundaryConverterInputs(legN, legN1));

            var caughtUp = new Dictionary<string, double>(StringComparer.Ordinal);
            var caughtUpConverted = new Dictionary<string, double>(StringComparer.Ordinal);
            CreditGapToResumedWindow(
                FirstWindowByStartUT(legN1.RouteHarvestWindows), gain, rates, gapSeconds,
                caughtUp, caughtUpConverted);
            if (caughtUp.Count == 0)
                return gain;
            gain = gain ?? new BridgedHarvestGain
            {
                BoundaryUT = legN1.StartUT,
                GapStartUT = legN.EndUT,
                Witnessed = new Dictionary<string, double>(StringComparer.Ordinal),
                Plausible = new Dictionary<string, double>(StringComparer.Ordinal),
                Converted = new Dictionary<string, double>(StringComparer.Ordinal),
                PlausibleConverted = new Dictionary<string, double>(StringComparer.Ordinal)
            };
            AddAllTo(gain.Plausible, caughtUp);
            gain.PlausibleConverted = gain.PlausibleConverted
                ?? new Dictionary<string, double>(StringComparer.Ordinal);
            AddAllTo(gain.PlausibleConverted, caughtUpConverted);
            return gain;
        }

        // The routable gains between two tank readings at the ends of a gap, each limited to the
        // converters' rate (null rates: unlimited), with the converter input used for them.
        // Null when nothing was gained.
        private static BridgedHarvestGain BuildBridgedGain(
            Dictionary<string, ResourceAmount> before,
            Dictionary<string, ResourceAmount> after,
            double gapStartUT,
            double boundaryUT,
            Dictionary<string, double> rates,
            List<string> inputNames)
        {
            if (after == null)
                return null;
            var gain = new BridgedHarvestGain
            {
                BoundaryUT = boundaryUT,
                GapStartUT = gapStartUT,
                Witnessed = new Dictionary<string, double>(StringComparer.Ordinal),
                Plausible = new Dictionary<string, double>(StringComparer.Ordinal)
            };
            foreach (KeyValuePair<string, ResourceAmount> kvp in after)
            {
                if (!ResourceTransferability.IsRoutableResource(kvp.Key, out _))
                    continue;
                double delta = kvp.Value.amount - GetAmount(before, kvp.Key);
                if (delta <= 0.0)
                    continue;
                AddTo(gain.Witnessed, kvp.Key, delta);
                AddTo(gain.Plausible, kvp.Key,
                    Math.Min(delta, RouteHarvestCapture.ComputePlausibleLimit(rates, kvp.Key, boundaryUT - gapStartUT)));
            }
            if (gain.Witnessed.Count == 0)
                return null;
            gain.Converted = RouteHarvestCapture.ComputeConvertedInputs(
                before, after, gain.Witnessed, 1.0, inputNames);
            gain.PlausibleConverted = RouteHarvestCapture.ComputeConvertedInputs(
                before, after, gain.Witnessed,
                RouteHarvestCapture.PlausibleShare(gain.Witnessed, gain.Plausible), inputNames);
            return gain;
        }

        // The converted-input names of the window(s) that made the D5 bridge legal
        // (leg N's last window closed at the stop, leg N+1's first opened at the
        // start), unioned; a qualifying window recorded before the list existed adds
        // none, and null when no qualifying window carries one (nothing is charged).
        private static List<string> BoundaryConverterInputs(Recording legN, Recording legN1)
        {
            List<string> names = null;
            RouteHarvestWindow last = LastWindowByStartUT(legN?.RouteHarvestWindows);
            if (last != null && last.ClosedAtRecordingStop)
                names = RouteHarvestCapture.MergeConverterInputs(names, last.ConverterInputs);
            RouteHarvestWindow first = FirstWindowByStartUT(legN1?.RouteHarvestWindows);
            if (first != null && first.OpenedAtRecordingStart)
                names = RouteHarvestCapture.MergeConverterInputs(names, first.ConverterInputs);
            return names;
        }

        // D5 bridge condition (c): leg N's LAST window closed at the recording
        // stop, or leg N+1's FIRST window opened at the recording start.
        private static bool WindowOpenAtBoundary(Recording legN, Recording legN1)
        {
            RouteHarvestWindow last = LastWindowByStartUT(legN?.RouteHarvestWindows);
            if (last != null && last.ClosedAtRecordingStop)
                return true;

            RouteHarvestWindow first = FirstWindowByStartUT(legN1?.RouteHarvestWindows);
            return first != null && first.OpenedAtRecordingStart;
        }

        // Bridge condition (d): either qualifying boundary window (leg N's last, closed
        // at the stop; leg N+1's first, opened at the start) carries the free-inputs mark.
        private static bool BoundaryWindowFreeInputsCheat(Recording legN, Recording legN1)
        {
            RouteHarvestWindow last = LastWindowByStartUT(legN?.RouteHarvestWindows);
            if (last != null && last.ClosedAtRecordingStop && last.FreeInputsCheat)
                return true;
            RouteHarvestWindow first = FirstWindowByStartUT(legN1?.RouteHarvestWindows);
            return first != null && first.OpenedAtRecordingStart && first.FreeInputsCheat;
        }

        // The rate bound of the window(s) that made the D5 bridge legal: the
        // larger rate per resource of leg N's last window (closed at the stop)
        // and leg N+1's first window (opened at the start). Null (unbounded)
        // when a qualifying window carries no rates.
        private static Dictionary<string, double> BoundaryPlausibleRates(Recording legN, Recording legN1)
        {
            Dictionary<string, double> rates = null;
            bool any = false;
            RouteHarvestWindow last = LastWindowByStartUT(legN?.RouteHarvestWindows);
            if (last != null && last.ClosedAtRecordingStop)
            {
                if (last.PlausibleRates == null)
                    return null;
                rates = last.PlausibleRates;
                any = true;
            }
            RouteHarvestWindow first = FirstWindowByStartUT(legN1?.RouteHarvestWindows);
            if (first != null && first.OpenedAtRecordingStart)
            {
                if (first.PlausibleRates == null)
                    return null;
                rates = any ? RouteHarvestCapture.MergePlausibleRates(rates, first.PlausibleRates)
                    : first.PlausibleRates;
                any = true;
            }
            return any ? rates : null;
        }

        private static RouteHarvestWindow FirstWindowByStartUT(List<RouteHarvestWindow> windows)
        {
            RouteHarvestWindow best = null;
            if (windows == null)
                return null;
            for (int i = 0; i < windows.Count; i++)
            {
                RouteHarvestWindow w = windows[i];
                if (w == null || double.IsNaN(w.StartUT))
                    continue;
                if (best == null || w.StartUT < best.StartUT)
                    best = w;
            }
            return best;
        }

        private static RouteHarvestWindow LastWindowByStartUT(List<RouteHarvestWindow> windows)
        {
            RouteHarvestWindow best = null;
            if (windows == null)
                return null;
            for (int i = 0; i < windows.Count; i++)
            {
                RouteHarvestWindow w = windows[i];
                if (w == null || double.IsNaN(w.StartUT))
                    continue;
                if (best == null || w.StartUT > best.StartUT)
                    best = w;
            }
            return best;
        }

        // ------------------------------------------------------------------
        // Scope-set helpers (order-insensitive pid-set comparisons)
        // ------------------------------------------------------------------

        internal static HashSet<uint> ToScopeSet(List<uint> pids)
        {
            if (pids == null)
                return null;
            return new HashSet<uint>(pids);
        }

        internal static bool ScopeEquals(HashSet<uint> a, HashSet<uint> b)
        {
            if (a == null || b == null || a.Count == 0 || b.Count == 0)
                return false;
            return a.Count == b.Count && a.IsSupersetOf(b);
        }

        /// <summary>True when <paramref name="outer"/> covers every pid in <paramref name="inner"/> (match or superset).</summary>
        internal static bool ScopeCovers(HashSet<uint> outer, HashSet<uint> inner)
        {
            if (outer == null || inner == null || outer.Count == 0 || inner.Count == 0)
                return false;
            return outer.IsSupersetOf(inner);
        }

        internal static bool ScopeOverlaps(HashSet<uint> a, HashSet<uint> b)
        {
            if (a == null || b == null || a.Count == 0 || b.Count == 0)
                return false;
            return a.Overlaps(b);
        }

        // ------------------------------------------------------------------
        // Small utilities
        // ------------------------------------------------------------------

        private static void AddNames(HashSet<string> names, Dictionary<string, ResourceAmount> manifest)
        {
            if (manifest == null)
                return;
            foreach (string name in manifest.Keys)
            {
                if (!string.IsNullOrEmpty(name))
                    names.Add(name);
            }
        }

        private static double GetAmount(Dictionary<string, ResourceAmount> manifest, string name)
        {
            return manifest != null && manifest.TryGetValue(name, out ResourceAmount ra)
                ? ra.amount
                : 0.0;
        }

        private static void AddTo(Dictionary<string, double> manifest, string name, double amount)
        {
            manifest.TryGetValue(name, out double existing);
            manifest[name] = existing + amount;
        }

        private static void AddAllTo(Dictionary<string, double> manifest, Dictionary<string, double> amounts)
        {
            if (amounts == null)
                return;
            foreach (KeyValuePair<string, double> kvp in amounts)
                AddTo(manifest, kvp.Key, kvp.Value);
        }

        /// <summary><c>Ore:100,LiquidFuel:2.5</c> in ordinal order (InvariantCulture, R format).</summary>
        internal static string FormatAmountsForLog(Dictionary<string, double> amounts)
        {
            if (amounts == null || amounts.Count == 0)
                return string.Empty;
            var names = new List<string>(amounts.Keys);
            names.Sort(StringComparer.Ordinal);
            var parts = new List<string>(names.Count);
            for (int i = 0; i < names.Count; i++)
                parts.Add(names[i] + ":" + amounts[names[i]].ToString("R", IC));
            return string.Join(",", parts);
        }

        // M2 logging plan: the legacy fallback is logged once per analysis in
        // Diagnostic mode (the one-shot Create Route / commit-time callers);
        // the ~1/second Quiet sweep folds into one shared rate-limited key so
        // the poll cannot spam.
        private static HarvestGainCheckResult LegacyWithLog(
            RouteAnalysisLogMode logMode, string reason, Recording source)
        {
            Diag(logMode, "harvest-legacy-fallback",
                $"RouteAnalysis harvest: lineage unresolved/manifest missing -> legacy analysis " +
                $"(reason={reason}) source={source?.RecordingId ?? "<none>"}");
            return HarvestGainCheckResult.Legacy(reason);
        }

        private static void Diag(RouteAnalysisLogMode logMode, string rateKey, string message)
        {
            if (logMode == RouteAnalysisLogMode.Diagnostic)
                ParsekLog.Info(Tag, message);
            else
                ParsekLog.VerboseRateLimited(Tag, rateKey, message);
        }
    }
}
