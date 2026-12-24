using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek.Logistics
{
    /// <summary>
    /// The ONE backing-mission helper for Supply Routes (design §0; plan Phase 0
    /// task 4 / Phase 1). A v0 single-stop route renders as a looped Mission
    /// segment over its source tree's <c>[launch .. dock]</c> path: rendering STOPS
    /// at the docking moment (playtest follow-up), so the docked-together combined
    /// vessel (the dock-merged child, which spans dock..undock) is NOT rendered.
    /// Since M-MIS-5 the dock itself is a composition interval boundary (the
    /// docked stretch keys as an <c>@dock</c> sub-interval starting AT the dock),
    /// so this trim is exact: before M-MIS-5 the merged child folded into the
    /// pre-dock interval and the rendered window actually ran to the UNDOCK.
    /// <para>
    /// N-stop note (M4a): a multi-stop route renders <c>[launch .. LAST dock]</c>.
    /// The caller passes the LAST stop's dock UT as <c>segmentEndUT</c>; the last
    /// dock is itself an interval boundary (M-MIS-5), so the single-UT end-trim
    /// covers everything at/after it (the docked combined sub-interval, the
    /// post-last-dock tail + the terminal peel) while the intermediate-undock
    /// survivor leg stays rendered. The <c>segmentEndUT</c> / "DOCK UT" wording
    /// below is the single-stop case; for N stops read it as the LAST dock.
    /// </para>
    /// This helper owns the route-side derivations:
    /// <list type="number">
    ///   <item><see cref="ComputeExcludedIntervalKeys"/> — which composition
    ///   intervals to drop so the rendered window end-trims to
    ///   <c>[launch .. dock]</c> (the docked combined-vessel tail AND the
    ///   post-undock survivor / payload tail are excluded).</item>
    ///   <item><see cref="ComputeAutoExcludedNewIntervalKeys"/> (M-MIS-9): which
    ///   intervals root at a recording UNKNOWN at route creation (a post-creation
    ///   branch) and are auto-excluded so the backing selection stays frozen to
    ///   the creation-time member set.</item>
    ///   <item><see cref="BuildMission"/> — the on-demand, route-owned
    ///   <see cref="Mission"/> object handed to <c>MissionLoopUnitBuilder.Build</c>.
    ///   It is NEVER inserted into <c>MissionStore</c>.</item>
    /// </list>
    /// </summary>
    /// <remarks>
    /// <para>
    /// Consumes the Missions structure / composition pipeline READ-ONLY:
    /// <c>MissionStructureBuilder.Build(tree)</c> →
    /// <c>MissionCompositionBuilder.Build(structure)</c>. The window START derives
    /// from the tree ROOT launch (<c>launchUT</c>, the root recording's StartUT),
    /// NOT from the mid-flight merged dock child. The END is the recorded DOCK UT
    /// (v0 stops rendering at the docking moment).
    /// </para>
    /// <para>
    /// This helper intentionally SKIPS <c>MissionThroughLineBuilder.Build</c>:
    /// verified safe because <c>MissionCompositionBuilder.Build</c> consumes only
    /// the <c>MissionStructure</c> (through-line construction is pure /
    /// non-mutating, so omitting it does not alter the composition the loop
    /// builder later derives from the same structure). The composition walk gives
    /// us everything the route derivation needs (selectable interval keys + their
    /// underlying recording ids).
    /// </para>
    /// <para>
    /// Phase 0 clock-ownership pin: the route's dispatch PHASE is owned by the
    /// loop-clock crossing detector + <c>Route.LastObservedLoopCycleIndex</c>, NOT
    /// by the Mission anchor. <c>MissionLoopUnitBuilder</c> floors the anchor to
    /// <c>spanEndUT</c>, so a <c>LoopAnchorUT</c>-valued anchor is silently
    /// overridden — the Mission's <c>LoopIntervalSeconds</c> drives render CADENCE
    /// only.
    /// </para>
    /// </remarks>
    internal static class RouteBackingMission
    {
        private const string Tag = "Route";

        /// <summary>
        /// Small UT epsilon for the straddling-interval boundary test. An interval
        /// whose start is at-or-after <c>segmentEndUT - Epsilon</c> is treated as
        /// past the segment end and excluded (for v0 this catches the dock-merged
        /// combined vessel, whose start IS the dock = segment end); an interval that
        /// merely ENDS at the segment end is kept (its start is strictly before).
        /// Tiny relative to any real flight timeline so it only resolves
        /// exact-boundary ties.
        /// </summary>
        internal const double BoundaryEpsilonSeconds = 1e-6;

        /// <summary>
        /// Derives the set of composition-interval keys
        /// (<c>MissionCompositionNode.HeadLegId</c>) to EXCLUDE so the backing
        /// mission renders only <c>[launchUT .. segmentEndUT]</c>. Pure.
        /// </summary>
        /// <param name="tree">Source recording tree (read-only).</param>
        /// <param name="segmentEndUT">End of the route segment: the recorded DOCK UT
        /// (single-stop v0), or the LAST stop's dock UT (N-stop, M4a). Since M-MIS-5
        /// the dock is itself a selectable interval boundary (the docked combined
        /// stretch keys as an <c>@dock</c> sub-interval STARTING at the dock), so the
        /// dock UT and the following undock UT are NO LONGER interchangeable here:
        /// passing the dock excludes the docked combined stretch (production
        /// behavior); passing the undock would keep it rendered. Everything at/after
        /// this UT — the docked sub-interval, the post-last-dock tail and the
        /// terminal peel — is excluded; the intermediate-undock survivor leg
        /// (StartUT before this UT) stays rendered.</param>
        /// <param name="launchUT">Start of the route segment (tree ROOT launch UT).</param>
        /// <returns>
        /// Excluded interval keys. Empty set on any guard failure (NaN inputs,
        /// <c>segmentEndUT &lt;= launchUT</c>, or no composition roots) — the whole
        /// segment renders, an honest fallback.
        /// </returns>
        internal static HashSet<string> ComputeExcludedIntervalKeys(
            RecordingTree tree, double segmentEndUT, double launchUT)
        {
            var excluded = new HashSet<string>();
            var ic = CultureInfo.InvariantCulture;

            // --- Guards: any malformed window renders the whole segment. ---
            if (tree == null)
            {
                ParsekLog.Verbose(Tag,
                    "ComputeExcludedIntervalKeys: tree=<null> -> empty (whole segment renders)");
                return excluded;
            }
            if (double.IsNaN(segmentEndUT) || double.IsNaN(launchUT))
            {
                ParsekLog.Verbose(Tag,
                    $"ComputeExcludedIntervalKeys: NaN window tree={tree.Id ?? "<null>"} " +
                    $"segmentEndUT={segmentEndUT.ToString("R", ic)} launchUT={launchUT.ToString("R", ic)} " +
                    "-> empty (whole segment renders)");
                return excluded;
            }
            if (segmentEndUT <= launchUT)
            {
                ParsekLog.Verbose(Tag,
                    $"ComputeExcludedIntervalKeys: segmentEndUT<=launchUT tree={tree.Id ?? "<null>"} " +
                    $"segmentEndUT={segmentEndUT.ToString("R", ic)} launchUT={launchUT.ToString("R", ic)} " +
                    "-> empty (whole segment renders)");
                return excluded;
            }

            // --- Build the composition pipeline (read-only Missions seam). ---
            // Deliberately NOT SuppressLogging-wrapped (M-MIS-5 build-time decision): this
            // helper and its two siblings below run once per route CREATION or once per
            // topology-signature change (ResolveAutoExcludedNewIntervalKeys gates the third
            // site), never per tick/frame, so the one-shot BuildMissionStructure /
            // BuildComposition summaries are bounded and valuable derivation diagnostics.
            MissionStructure structure = MissionStructureBuilder.Build(tree);
            List<MissionCompositionNode> roots = MissionCompositionBuilder.Build(structure);
            if (roots == null || roots.Count == 0)
            {
                ParsekLog.Verbose(Tag,
                    $"ComputeExcludedIntervalKeys: no composition roots tree={tree.Id ?? "<null>"} " +
                    "-> empty (whole segment renders)");
                return excluded;
            }

            // Collect the recording ids that separated at the route's TERMINAL
            // Undock branch point (the first one at or after segmentEndUT). Keying the trim on
            // these (rather than a pure StartUT scan) is robust against
            // structural-peel edge clamping: MissionComposition clamps a peel UT
            // into [runStart, runEnd], so a leg's StartUT can drift; the
            // branch-point child ids are authoritative for "this leg came off at
            // undock". A leg's interval is post-undock if it (or its synthetic seg
            // children, keyed as "<headLegId>/segN") roots at such a leg.
            //
            // Scoped to the terminal undock (Phase 1 review carry-forward): an
            // earlier in-flight undock (a mid-mission separation BEFORE the route's
            // dock cycle) must NOT trim the survivor that continues on to the dock.
            // An undock before segmentEndUT is therefore never picked, however short the
            // hop from it to the last dock was beside the stay that follows the dock.
            // WalkAndClassify excludes on StartUT >= boundary OR roots-at-undock-
            // child (the disjunction is deliberate: the undock-child disjunct is
            // belt-and-suspenders for post-undock survivor legs whose StartUT
            // drifted before the boundary; member through-line keys base at the
            // head leg and never at undock children, so it cannot drop them).
            var undockChildLegIds = CollectUndockChildLegIdsFrom(tree, segmentEndUT, segmentEndUT - BoundaryEpsilonSeconds);

            // --- Walk every selectable interval; exclude post-undock ones. ---
            int scanned = 0;
            int excludedCount = 0;
            int keptCount = 0;
            double boundary = segmentEndUT - BoundaryEpsilonSeconds;
            for (int i = 0; i < roots.Count; i++)
            {
                WalkAndClassify(roots[i], boundary, undockChildLegIds, excluded,
                    ref scanned, ref excludedCount, ref keptCount);
            }

            ParsekLog.Verbose(Tag,
                $"ComputeExcludedIntervalKeys: tree={tree.Id ?? "<null>"} " +
                $"segmentEndUT={segmentEndUT.ToString("R", ic)} launchUT={launchUT.ToString("R", ic)} " +
                $"scanned={scanned.ToString(ic)} excluded={excludedCount.ToString(ic)} " +
                $"kept={keptCount.ToString(ic)} undockChildren={undockChildLegIds.Count.ToString(ic)}");
            return excluded;
        }

        /// <summary>
        /// (M-MIS-5 P2b) Start-side counterpart of
        /// <see cref="ComputeExcludedIntervalKeys"/>: derives the interval keys to
        /// EXCLUDE so the backing mission's rendered window STARTS at
        /// <paramref name="segmentStartUT"/> (the route's ORIGIN UNDOCK, per the
        /// P2b OQ1 decision) instead of the tree-root launch. Pure. Only invoked
        /// for mid-tree docked-origin (shuttle) routes; launch-rooted routes never
        /// call it (byte-identity). The caller UNIONs the result with the end-trim
        /// set.
        /// </summary>
        /// <param name="tree">Source recording tree (read-only).</param>
        /// <param name="segmentStartUT">Start of the route segment: the origin
        /// window's UNDOCK UT. The origin undock is a structural peel edge, so the
        /// docked origin stretch (<c>[originDock .. originUndock)</c>) ENDS exactly
        /// here and is excluded; the transit leg STARTS here and is kept.</param>
        /// <returns>
        /// Excluded interval keys. Empty set on any guard failure (null tree, NaN
        /// or non-positive <paramref name="segmentStartUT"/>, no composition
        /// roots) — the whole segment renders, an honest fallback; the RouteBuilder
        /// span check then rejects the mid-tree route rather than building a
        /// wrong-span one.
        /// </returns>
        /// <param name="transporterLastDockUT">A stop start only
        /// (plan-route-loop-start-choice.md 2.5): the loop's last dock. An origin-undock
        /// child on the transporter's own line (the ancestry of the Dock branch point
        /// there) is then not cut as an undock child: when the docked recording keeps the
        /// depot's identity, the composition's line follows the depot out of the start
        /// undock and the transport's leg is the peeled child, which the plain rule would
        /// cut; the stop-start exclusions cut the depot's leg instead. NaN (the default),
        /// or no Dock branch point at that UT, is the plain rule.</param>
        internal static HashSet<string> ComputeStartExcludedIntervalKeys(
            RecordingTree tree, double segmentStartUT, double transporterLastDockUT = double.NaN)
        {
            return ComputeStartExcludedIntervalKeys(tree, segmentStartUT, transporterLastDockUT,
                lineOnlyWhenPeeled: false, out _, out _);
        }

        /// <summary>
        /// The start-side trim of a mid-tree docked-origin route, the one rule the builder
        /// (<c>RouteBuilder.BuildRoute</c>, and through it the Trim window's dry build) and
        /// the auto-exclude re-derivation (<see cref="ComputeAutoExcludedNewIntervalKeys"/>)
        /// both read, so they never disagree. Pure. A route whose loop starts at the origin
        /// undock draws the transport's leg out of that undock and never the origin depot's
        /// own leg, whichever vessel kept the docked recording's name:
        /// <list type="bullet">
        /// <item>a Stop start (<paramref name="isStopStart"/>): the start trim with the
        /// transporter's line to <paramref name="lastDockUT"/>, unioned with
        /// <see cref="ComputeStopStartExcludedIntervalKeys(RecordingTree, double, double, out string)"/>;</item>
        /// <item>a Default start whose transport left the origin undock as the peeled child
        /// (the docked recording kept the depot's identity, so the composition's line follows
        /// the depot): the same set as a Stop start (<paramref name="peeledTransport"/> true);</item>
        /// <item>any other Default start: the plain start trim, unchanged.</item>
        /// </list>
        /// <paramref name="unresolvedReason"/> is the stop-start set's reason it cannot be
        /// trusted (the builder refuses <c>start-trim-unresolved</c> on it), null otherwise.
        /// <paramref name="peeledTransport"/> is true when the peeled rule's set is returned.
        /// <para><paramref name="savedExcludedKeys"/> (the auto-exclude only; null for a new
        /// build): a SAVED route keeps the rule it was built under. A multi-stop Default
        /// route with a peeled transport could build under the plain rule before the peeled
        /// rule existed (the span check compares only the two ends, and a leg peeled at a
        /// later stop can supply the end), so when the saved set already cuts a key the plain
        /// rule cuts and the peeled rule keeps (the transport's peeled-child leg), the plain
        /// set is returned instead: re-deriving the peeled rule would add the depot's own leg
        /// to a set that still cuts the transport's, and shrink the saved loop's span.</para>
        /// </summary>
        internal static HashSet<string> ComputeOriginStartExcludedIntervalKeys(
            RecordingTree tree, double originUndockUT, double lastDockUT, bool isStopStart,
            out string unresolvedReason, out bool peeledTransport,
            ICollection<string> savedExcludedKeys = null)
        {
            unresolvedReason = null;
            peeledTransport = false;
            if (isStopStart)
            {
                HashSet<string> stopKeys = ComputeStartExcludedIntervalKeys(tree, originUndockUT, lastDockUT);
                stopKeys.UnionWith(ComputeStopStartExcludedIntervalKeys(
                    tree, originUndockUT, lastDockUT, out unresolvedReason));
                return stopKeys;
            }

            HashSet<string> keys = ComputeStartExcludedIntervalKeys(tree, originUndockUT, lastDockUT,
                lineOnlyWhenPeeled: true, out peeledTransport, out HashSet<string> plainKeys);
            if (!peeledTransport)
                return keys;
            keys.UnionWith(ComputeStopStartExcludedIntervalKeys(
                tree, originUndockUT, lastDockUT, out string peeledUnresolved,
                out HashSet<string> transportKeys));
            if (savedExcludedKeys == null)
            {
                unresolvedReason = peeledUnresolved;
                return keys;
            }

            // Keys the plain rule cuts and the peeled rule keeps: the transport's leg. Not the
            // docked stretches kept on a station's line (transportKeys): a route built under the
            // peeled rule before they were kept has them cut too, so they tell the rules apart
            // for neither.
            int plainOnlyCount = 0;
            int plainOnlySaved = 0;
            var plainOnlyKeys = new List<string>();
            foreach (string key in plainKeys)
            {
                if (keys.Contains(key) || transportKeys.Contains(key))
                    continue;
                plainOnlyCount++;
                plainOnlyKeys.Add(key);
                if (savedExcludedKeys.Contains(key))
                    plainOnlySaved++;
            }
            plainOnlyKeys.Sort(StringComparer.Ordinal);
            var ic = CultureInfo.InvariantCulture;
            bool savedPlain = plainOnlySaved > 0;
            ParsekLog.Verbose(Tag,
                $"ComputeOriginStartExcludedIntervalKeys: tree={tree?.Id ?? "<null>"} " +
                $"originUndockUT={originUndockUT.ToString("R", ic)} peeledTransport=1 " +
                $"plainOnlyKeys={plainOnlyCount.ToString(ic)} [{string.Join(",", plainOnlyKeys)}] " +
                $"savedPlainOnly={plainOnlySaved.ToString(ic)} " +
                (savedPlain
                    ? "savedRule=plain -> plain rule (the saved route was built under it)"
                    : "savedRule=peeled -> stop-start rule"));
            if (savedPlain)
            {
                peeledTransport = false;
                return plainKeys;
            }
            unresolvedReason = peeledUnresolved;
            return keys;
        }

        // lineOnlyWhenPeeled (a Default start): the transporter's line is read, but its set
        // is taken only when it keeps something the plain rule cuts, which is the transport's
        // own leg when it left the origin undock as the peeled child (peeledTransport); any
        // other shape returns the plain set and logs the plain line, byte-identical.
        // plainKeys is the plain set (when lineOnlyWhenPeeled), else the returned set.
        private static HashSet<string> ComputeStartExcludedIntervalKeys(
            RecordingTree tree, double segmentStartUT, double transporterLastDockUT,
            bool lineOnlyWhenPeeled, out bool peeledTransport, out HashSet<string> plainKeys)
        {
            peeledTransport = false;
            var excluded = new HashSet<string>();
            plainKeys = excluded;
            var ic = CultureInfo.InvariantCulture;

            if (tree == null)
            {
                ParsekLog.Verbose(Tag,
                    "ComputeStartExcludedIntervalKeys: tree=<null> -> empty (no start trim)");
                return excluded;
            }
            if (double.IsNaN(segmentStartUT) || double.IsInfinity(segmentStartUT)
                || segmentStartUT <= 0.0)
            {
                ParsekLog.Verbose(Tag,
                    $"ComputeStartExcludedIntervalKeys: bad segmentStartUT tree={tree.Id ?? "<null>"} " +
                    $"segmentStartUT={segmentStartUT.ToString("R", ic)} -> empty (no start trim)");
                return excluded;
            }

            MissionStructure structure = MissionStructureBuilder.Build(tree);
            List<MissionCompositionNode> roots = MissionCompositionBuilder.Build(structure);
            if (roots == null || roots.Count == 0)
            {
                ParsekLog.Verbose(Tag,
                    $"ComputeStartExcludedIntervalKeys: no composition roots tree={tree.Id ?? "<null>"} " +
                    "-> empty (no start trim)");
                return excluded;
            }

            // The legs that separated at the ORIGIN undock (the Undock branch point
            // nearest segmentStartUT, none earlier than the edge slack: the picker the
            // end trim uses for its terminal undock). Through-line intervals key off the run HEAD
            // and are never caught by this set, so the transport's own post-undock
            // transit leg stays kept; what it catches is the depot-side offshoot
            // line, which starts AT the origin undock (EndUT past the boundary) and
            // would otherwise render a ghost depot on top of the live one. A shape
            // where the window-carrying transit leg itself is the offshoot line
            // (the recorder followed the depot) gets over-excluded here and is
            // rejected by the RouteBuilder span check — fail closed.
            var originUndockChildLegIds = CollectUndockChildLegIdsFrom(
                tree, segmentStartUT, segmentStartUT - OriginUndockEdgeSlackSeconds);

            // The composition's origin-undock edge sits at the peeled child's
            // StartUT, which is its first committed sample: a background child
            // starts a physics frame or two after the undock UT the route window
            // stamps (and the optimizer re-stamps its explicit start to that
            // sample). Move the boundary up to the latest origin-undock child
            // start within OriginUndockEdgeSlackSeconds so the docked origin
            // stretch, which ends at that edge, is still excluded.
            double edgeUT = ResolveOriginUndockEdgeUT(tree, originUndockChildLegIds, segmentStartUT);

            // The transport's child is told apart only when exactly one origin-undock
            // child is on the transporter's line; with more (an unresolved merge put the
            // depot's leg on the line too) or none, the plain rule cuts every child, and
            // a transport that left as the peeled child is then refused by the span check.
            int transporterChildrenKept = 0;
            int transporterChildrenOnLine = -1;
            int unresolvedMerges = 0;
            HashSet<string> transporterLine = double.IsNaN(transporterLastDockUT)
                ? null
                : ResolveTransporterLine(tree, transporterLastDockUT, out unresolvedMerges);
            HashSet<string> plainChildLegIds = lineOnlyWhenPeeled
                ? new HashSet<string>(originUndockChildLegIds)
                : null;
            if (transporterLine != null)
            {
                transporterChildrenOnLine = CountOnLine(originUndockChildLegIds, transporterLine);
                if (transporterChildrenOnLine == 1)
                {
                    int before = originUndockChildLegIds.Count;
                    originUndockChildLegIds.ExceptWith(transporterLine);
                    transporterChildrenKept = before - originUndockChildLegIds.Count;
                }
            }

            // Exclude every selectable interval that ENDS at/before the origin
            // start (symmetric epsilon rule: an interval ending exactly at the
            // origin undock — the docked origin stretch — is excluded; an interval
            // STARTING there is kept).
            int scanned = 0;
            int excludedCount = 0;
            int keptCount = 0;
            double boundary = edgeUT + BoundaryEpsilonSeconds;
            for (int i = 0; i < roots.Count; i++)
            {
                WalkAndClassifyStart(roots[i], boundary, originUndockChildLegIds, excluded,
                    ref scanned, ref excludedCount, ref keptCount);
            }

            if (lineOnlyWhenPeeled)
            {
                var plain = new HashSet<string>();
                int plainScanned = 0;
                int plainExcluded = 0;
                int plainKept = 0;
                for (int i = 0; i < roots.Count; i++)
                {
                    WalkAndClassifyStart(roots[i], boundary, plainChildLegIds, plain,
                        ref plainScanned, ref plainExcluded, ref plainKept);
                }
                plainKeys = plain;
                peeledTransport = transporterChildrenKept > 0 && !plain.SetEquals(excluded);
                if (!peeledTransport)
                {
                    // The transport flew on along the composition's line: the plain rule
                    // already keeps its leg, and its set and line stay as they were.
                    ParsekLog.Verbose(Tag,
                        $"ComputeStartExcludedIntervalKeys: tree={tree.Id ?? "<null>"} " +
                        $"segmentStartUT={segmentStartUT.ToString("R", ic)} " +
                        $"edgeUT={edgeUT.ToString("R", ic)} " +
                        $"scanned={plainScanned.ToString(ic)} excluded={plainExcluded.ToString(ic)} " +
                        $"kept={plainKept.ToString(ic)} originUndockChildren={plainChildLegIds.Count.ToString(ic)}");
                    return plain;
                }
            }

            ParsekLog.Verbose(Tag,
                $"ComputeStartExcludedIntervalKeys: tree={tree.Id ?? "<null>"} " +
                $"segmentStartUT={segmentStartUT.ToString("R", ic)} " +
                $"edgeUT={edgeUT.ToString("R", ic)} " +
                $"scanned={scanned.ToString(ic)} excluded={excludedCount.ToString(ic)} " +
                $"kept={keptCount.ToString(ic)} originUndockChildren={originUndockChildLegIds.Count.ToString(ic)}" +
                (transporterLine != null
                    ? $" transporterChildrenOnLine={transporterChildrenOnLine.ToString(ic)}" +
                      $" transporterChildrenKept={transporterChildrenKept.ToString(ic)}" +
                      $" unresolvedMerges={unresolvedMerges.ToString(ic)}" +
                      (transporterChildrenOnLine == 1 ? string.Empty : " -> plain rule")
                    : string.Empty) +
                (peeledTransport ? " peeledTransport=1 -> stop-start rule" : string.Empty));
            return excluded;
        }

        /// <summary>
        /// Stop-start counterpart of <see cref="ComputeStartExcludedIntervalKeys"/>
        /// (plan-route-loop-start-choice.md 2.5), unioned on top of it for a route
        /// whose loop starts at a chosen stop. Pure. Two further exclusions:
        /// <list type="number">
        /// <item>every vessel that separated from the cargo carrier BEFORE the
        /// start (a dropped stage, a transfer stage parked in orbit), whatever its
        /// end UT, with everything that later came off it. The carrier is the
        /// owner line of the intervals that begin at the start undock and are not
        /// its depot-side offshoot; an interval of another owner line that began
        /// before the start is a pre-start separation. Anything that separates
        /// from the carrier after the start stays drawn.</item>
        /// <item>the depot-side offshoot of every undock between the start and
        /// <paramref name="lastDockUT"/>, the loop's last dock
        /// (<see cref="CollectSpanOffshoots"/>, read from the tree, so a stop the
        /// clamp dropped is cut like a kept one), so a depot left behind at an
        /// earlier stop does not draw a ghost or stretch the loop span. An interval of such
        /// a depot's line in which the transport is docked to it again is kept
        /// (<see cref="KeepTransportIntervals"/>).</item>
        /// </list>
        /// Returns an empty set on any guard failure or when no carrier line is
        /// found (logged). An undock in the span whose depot side cannot be told apart
        /// (both children on the transporter's line) is not cut and the rest is still
        /// applied. The builder refuses on a non-null <c>unresolvedReason</c> (no
        /// carrier, or such an undock), because the set then cannot be trusted to cut
        /// every depot (a depot leg that ends inside the span leaves the span check
        /// unchanged); the auto-exclude reads the set alone.
        /// </summary>
        /// <param name="unresolvedReason">Why the set cannot be trusted:
        /// <c>no-carrier</c> or <c>ambiguous-undock-in-span</c>; null when it can.</param>
        internal static HashSet<string> ComputeStopStartExcludedIntervalKeys(
            RecordingTree tree, double segmentStartUT, double lastDockUT, out string unresolvedReason)
        {
            return ComputeStopStartExcludedIntervalKeys(
                tree, segmentStartUT, lastDockUT, out unresolvedReason, out _);
        }

        // transportKeys: the keys KeepTransportIntervals took back out of the depot sides.
        private static HashSet<string> ComputeStopStartExcludedIntervalKeys(
            RecordingTree tree, double segmentStartUT, double lastDockUT, out string unresolvedReason,
            out HashSet<string> transportKeys)
        {
            unresolvedReason = null;
            transportKeys = new HashSet<string>(StringComparer.Ordinal);
            var excluded = new HashSet<string>();
            var ic = CultureInfo.InvariantCulture;

            if (tree == null || double.IsNaN(segmentStartUT) || double.IsInfinity(segmentStartUT)
                || segmentStartUT <= 0.0)
            {
                ParsekLog.Verbose(Tag,
                    $"ComputeStopStartExcludedIntervalKeys: guard tree={(tree == null ? "<null>" : tree.Id ?? "<null>")} " +
                    $"segmentStartUT={segmentStartUT.ToString("R", ic)} -> empty");
                return excluded;
            }

            MissionStructure structure = MissionStructureBuilder.Build(tree);
            List<MissionCompositionNode> roots = MissionCompositionBuilder.Build(structure);
            if (roots == null || roots.Count == 0)
            {
                ParsekLog.Verbose(Tag,
                    $"ComputeStopStartExcludedIntervalKeys: no composition roots tree={tree.Id ?? "<null>"} -> empty");
                return excluded;
            }

            HashSet<string> originUndockChildLegIds = CollectUndockChildLegIdsFrom(
                tree, segmentStartUT, segmentStartUT - OriginUndockEdgeSlackSeconds);
            double edgeUT = ResolveOriginUndockEdgeUT(tree, originUndockChildLegIds, segmentStartUT);

            // The start undock's depot side. With the transporter's line known (the
            // ancestry of the last dock), the child on it is the transport, whichever
            // child the composition's line follows: when the docked recording keeps
            // the depot's identity, the line follows the depot out of the undock (the
            // depot's leg is a /segN interval of the line the transport flew in on)
            // and the transport's leg is the peeled child. Those depot-line keys are
            // cut and never read as the carrier. Unknown line: every child counts.
            // Only when exactly one child is on the line; otherwise (an unresolved merge
            // put the depot's leg on the line too) every child counts, as with the line
            // unknown, and the depot's leg is cut by the plain start trim or the build
            // refuses on the span.
            HashSet<string> transporterLine = ResolveTransporterLine(tree, lastDockUT, out int unresolvedMerges);
            var startDepotChildren = new HashSet<string>(originUndockChildLegIds, StringComparer.Ordinal);
            var startDepotLineKeys = new HashSet<string>(StringComparer.Ordinal);
            int startChildrenOnLine = -1;
            if (transporterLine != null)
            {
                startChildrenOnLine = CountOnLine(originUndockChildLegIds, transporterLine);
                if (startChildrenOnLine == 1)
                {
                    startDepotChildren.ExceptWith(transporterLine);
                    CollectDepotLineKeys(tree, structure, roots, transporterLine,
                        segmentStartUT - OriginUndockEdgeSlackSeconds, edgeUT + OriginUndockEdgeSlackSeconds,
                        startDepotLineKeys, out _);
                    if (unresolvedMerges == 0)
                        KeepTransportIntervals(tree, roots, transporterLine, lastDockUT,
                            startDepotLineKeys, transportKeys);
                }
            }

            var carrierOwners = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < roots.Count; i++)
                CollectCarrierOwners(roots[i], segmentStartUT - OriginUndockEdgeSlackSeconds,
                    edgeUT + OriginUndockEdgeSlackSeconds, startDepotChildren, startDepotLineKeys, carrierOwners);
            if (carrierOwners.Count == 0)
            {
                ParsekLog.Info(Tag,
                    $"ComputeStopStartExcludedIntervalKeys: no carrier line starts at the start undock " +
                    $"tree={tree.Id ?? "<null>"} segmentStartUT={segmentStartUT.ToString("R", ic)} " +
                    "-> empty, unresolved=no-carrier (the build refuses)");
                unresolvedReason = "no-carrier";
                return excluded;
            }

            int intermediateUndocks = CollectSpanOffshoots(tree, structure, roots,
                edgeUT + OriginUndockEdgeSlackSeconds, lastDockUT,
                out HashSet<string> offshootLegIds, out HashSet<string> stationLineKeys,
                out int ambiguousUndocks);
            // An undock in the span with both children on the line keeps its depot side
            // (CollectSpanOffshoots skips it); everything else is still cut, and the
            // reason makes the builder refuse: a depot leg that ends inside the span
            // would be drawn on top of the live depot without moving the span.
            if (ambiguousUndocks > 0)
            {
                unresolvedReason = "ambiguous-undock-in-span";
                ParsekLog.Info(Tag,
                    $"ComputeStopStartExcludedIntervalKeys: cannot tell the depot side of an undock in the span " +
                    $"tree={tree.Id ?? "<null>"} segmentStartUT={segmentStartUT.ToString("R", ic)} " +
                    $"ambiguousUndocks={ambiguousUndocks.ToString(ic)} unresolvedMerges={unresolvedMerges.ToString(ic)} " +
                    $"-> unresolved={unresolvedReason} (the build refuses)");
            }
            if (unresolvedMerges == 0 && ambiguousUndocks == 0)
                KeepTransportIntervals(tree, roots, transporterLine, lastDockUT, stationLineKeys, transportKeys);
            stationLineKeys.UnionWith(startDepotLineKeys);

            int scanned = 0;
            int preStart = 0;
            int offshoots = 0;
            double boundary = edgeUT + BoundaryEpsilonSeconds;
            for (int i = 0; i < roots.Count; i++)
            {
                WalkAndClassifyStopStart(roots[i], boundary, carrierOwners, offshootLegIds, stationLineKeys,
                    transportKeys, inheritedExcluded: false, excluded, ref scanned, ref preStart, ref offshoots);
            }

            ParsekLog.Verbose(Tag,
                $"ComputeStopStartExcludedIntervalKeys: tree={tree.Id ?? "<null>"} " +
                $"segmentStartUT={segmentStartUT.ToString("R", ic)} edgeUT={edgeUT.ToString("R", ic)} " +
                $"carriers=[{string.Join(",", SortedOrdinal(carrierOwners))}] scanned={scanned.ToString(ic)} " +
                $"preStartSeparations={preStart.ToString(ic)} intermediateOffshoots={offshoots.ToString(ic)} " +
                $"intermediateUndocks={intermediateUndocks.ToString(ic)} " +
                $"startDepotLineKeys={startDepotLineKeys.Count.ToString(ic)} " +
                $"startChildrenOnLine={startChildrenOnLine.ToString(ic)} unresolvedMerges={unresolvedMerges.ToString(ic)} " +
                $"transportKeysKept={transportKeys.Count.ToString(ic)}");
            return excluded;
        }

        /// <summary>
        /// Mining-site counterpart of <see cref="ComputeStopStartExcludedIntervalKeys"/>
        /// (plan-route-loop-start-choice.md 2.4 and 2.5) for a route whose loop starts at
        /// T, the first contributing harvest window's open, which is no branch point.
        /// Pure. Excludes every selectable interval that ends at or before T; every
        /// interval of another owner line than the carrier that began before T, with
        /// everything below it (a dropped stage, a parked transfer stage); and the
        /// depot-side offshoot of every undock between T and <paramref name="lastDockUT"/>
        /// (<see cref="CollectSpanOffshoots"/>). The carrier lines are the owners of the
        /// intervals that straddle T and whose head leg is on the transport's own line to
        /// the route's last stop (<paramref name="arrivalRecordingIds"/>, the last stop's
        /// dock-merged recording, walked back by <see cref="RouteHarvestAnalysis.CollectCarrierLineIds"/>
        /// with the transport scope of its cargo window at <paramref name="lastDockUT"/>: the
        /// same line whose harvest windows the analysis credits), so a separate miner is
        /// not drawn. The carrier interval that straddles T stays; the backing
        /// mission's span floor (<see cref="Mission.SpanStartFloorUT"/>) clips it to T.
        /// Returns an empty set on any guard failure or when no carrier is found
        /// (logged). An undock whose depot side cannot be told apart (both children on
        /// the transporter's line) is skipped and the rest is still applied: before T
        /// its depot-line keys are not taken out of the carrier candidates, in the span
        /// its depot side is not cut. The builder reads the overload with
        /// <c>unresolvedReason</c> and refuses on a non-null reason, because its span
        /// check is one-sided on the start (an earlier derived start is clipped by the
        /// floor), so an under-excluded set would build and draw a depot over the live one.
        /// </summary>
        internal static HashSet<string> ComputeHarvestStartExcludedIntervalKeys(
            RecordingTree tree, double startUT, IList<string> arrivalRecordingIds,
            double lastDockUT)
        {
            return ComputeHarvestStartExcludedIntervalKeys(tree, startUT, arrivalRecordingIds,
                lastDockUT, out _);
        }

        /// <summary>
        /// <see cref="ComputeHarvestStartExcludedIntervalKeys(RecordingTree, double, IList{string}, double)"/>
        /// with the reason the set cannot be trusted, null when it can:
        /// <c>no-carrier</c>; <c>ambiguous-undock-before-start</c> when an undock up to T
        /// cannot be told apart and more than one interval holding T is a carrier
        /// candidate (the depot's leg may be one); <c>ambiguous-undock-in-span</c>. Pure.
        /// </summary>
        internal static HashSet<string> ComputeHarvestStartExcludedIntervalKeys(
            RecordingTree tree, double startUT, IList<string> arrivalRecordingIds,
            double lastDockUT, out string unresolvedReason)
        {
            unresolvedReason = null;
            var excluded = new HashSet<string>();
            var ic = CultureInfo.InvariantCulture;
            if (tree?.Recordings == null || double.IsNaN(startUT) || double.IsInfinity(startUT)
                || startUT <= 0.0 || arrivalRecordingIds == null || arrivalRecordingIds.Count == 0)
            {
                ParsekLog.Verbose(Tag,
                    $"ComputeHarvestStartExcludedIntervalKeys: guard tree={(tree == null ? "<null>" : tree.Id ?? "<null>")} " +
                    $"startUT={startUT.ToString("R", ic)} -> empty");
                return excluded;
            }

            MissionStructure structure = MissionStructureBuilder.Build(tree);
            List<MissionCompositionNode> roots = MissionCompositionBuilder.Build(structure);
            if (roots == null || roots.Count == 0)
            {
                ParsekLog.Verbose(Tag,
                    $"ComputeHarvestStartExcludedIntervalKeys: no composition roots tree={tree.Id ?? "<null>"} -> empty");
                return excluded;
            }

            HashSet<string> onTheWay = CollectHarvestCarrierLine(tree, arrivalRecordingIds, lastDockUT);
            double boundary = startUT + BoundaryEpsilonSeconds;
            // The depot side of every undock up to T: when the docked recording kept
            // the depot's identity, the depot's leg out of that undock is a /segN
            // interval of a line whose head is on the way, so it must not be read as
            // the carrier (a depot still alive at T would be drawn and stretch the span).
            // An undock up to T with more than one child on the line cannot be told
            // apart: it contributes no keys, so the depot's leg could be read as the
            // carrier. The transport's own interval holds T, so that shows as a second
            // carrier candidate; with exactly one the depot is not the carrier and its
            // leg is cut below as a pre-start separation.
            var preStartDepotLineKeys = new HashSet<string>(StringComparer.Ordinal);
            HashSet<string> transporterLine = ResolveTransporterLine(tree, lastDockUT, out int unresolvedMerges);
            int ambiguousPreStart = 0;
            var transportKeys = new HashSet<string>(StringComparer.Ordinal);
            if (transporterLine != null)
            {
                CollectDepotLineKeys(tree, structure, roots, transporterLine,
                    double.NegativeInfinity, startUT, preStartDepotLineKeys, out ambiguousPreStart);
                if (unresolvedMerges == 0 && ambiguousPreStart == 0)
                    KeepTransportIntervals(tree, roots, transporterLine, lastDockUT,
                        preStartDepotLineKeys, transportKeys);
            }
            var carrierOwners = new HashSet<string>(StringComparer.Ordinal);
            int carrierCandidates = 0;
            for (int i = 0; i < roots.Count; i++)
                CollectHarvestCarrierOwners(roots[i], boundary, onTheWay, preStartDepotLineKeys, carrierOwners,
                    ref carrierCandidates);
            if (carrierOwners.Count == 0)
            {
                ParsekLog.Info(Tag,
                    $"ComputeHarvestStartExcludedIntervalKeys: no carrier interval holds the mining start " +
                    $"tree={tree.Id ?? "<null>"} startUT={startUT.ToString("R", ic)} " +
                    "-> empty, unresolved=no-carrier (the build refuses)");
                unresolvedReason = "no-carrier";
                return excluded;
            }
            if (ambiguousPreStart > 0)
            {
                bool told = carrierCandidates == 1;
                if (!told)
                    unresolvedReason = "ambiguous-undock-before-start";
                ParsekLog.Info(Tag,
                    $"ComputeHarvestStartExcludedIntervalKeys: cannot tell the depot side of an undock before the mining start " +
                    $"tree={tree.Id ?? "<null>"} startUT={startUT.ToString("R", ic)} " +
                    $"ambiguousUndocks={ambiguousPreStart.ToString(ic)} unresolvedMerges={unresolvedMerges.ToString(ic)} " +
                    $"carrierCandidates={carrierCandidates.ToString(ic)} " +
                    (told
                        ? "-> one carrier candidate, the undock's depot side is cut as a pre-start separation"
                        : $"-> unresolved={unresolvedReason} (the build refuses)"));
            }

            int scanned = 0;
            int endedBefore = 0;
            int kept = 0;
            var noUndockChildren = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < roots.Count; i++)
                WalkAndClassifyStart(roots[i], boundary, noUndockChildren, excluded,
                    ref scanned, ref endedBefore, ref kept);

            int undocks = CollectSpanOffshoots(tree, structure, roots, startUT, lastDockUT,
                out HashSet<string> offshootLegIds, out HashSet<string> stationLineKeys,
                out int ambiguousUndocks);
            // As on a Stop start: the ambiguous undock keeps its depot side, the rest
            // is still cut, and the builder refuses.
            if (ambiguousUndocks > 0)
            {
                unresolvedReason = unresolvedReason ?? "ambiguous-undock-in-span";
                ParsekLog.Info(Tag,
                    $"ComputeHarvestStartExcludedIntervalKeys: cannot tell the depot side of an undock in the span " +
                    $"tree={tree.Id ?? "<null>"} startUT={startUT.ToString("R", ic)} " +
                    $"ambiguousUndocks={ambiguousUndocks.ToString(ic)} unresolvedMerges={unresolvedMerges.ToString(ic)} " +
                    "-> unresolved=ambiguous-undock-in-span (the build refuses)");
            }
            if (unresolvedMerges == 0 && ambiguousUndocks == 0)
                KeepTransportIntervals(tree, roots, transporterLine, lastDockUT, stationLineKeys, transportKeys);
            stationLineKeys.UnionWith(preStartDepotLineKeys);
            int walked = 0;
            int preStart = 0;
            int offshoots = 0;
            for (int i = 0; i < roots.Count; i++)
                WalkAndClassifyStopStart(roots[i], boundary, carrierOwners, offshootLegIds, stationLineKeys,
                    transportKeys, inheritedExcluded: false, excluded, ref walked, ref preStart, ref offshoots);

            ParsekLog.Verbose(Tag,
                $"ComputeHarvestStartExcludedIntervalKeys: tree={tree.Id ?? "<null>"} " +
                $"startUT={startUT.ToString("R", ic)} carriers=[{string.Join(",", SortedOrdinal(carrierOwners))}] " +
                $"scanned={scanned.ToString(ic)} endedBefore={endedBefore.ToString(ic)} " +
                $"preStartSeparations={preStart.ToString(ic)} intermediateOffshoots={offshoots.ToString(ic)} " +
                $"intermediateUndocks={undocks.ToString(ic)} preStartDepotLineKeys={preStartDepotLineKeys.Count.ToString(ic)} " +
                $"transportKeysKept={transportKeys.Count.ToString(ic)} " +
                $"excluded={excluded.Count.ToString(ic)} unresolved={unresolvedReason ?? "none"}");
            return excluded;
        }

        // The transport's own line to the last stop, the set the analysis reads
        // harvest windows from (RouteAnalysisEngine.CarrierLineOf): walked back from
        // each arrival recording with the transport scope of its cargo window
        // nearest lastDockUT (none: a merge with several parents ends the walk).
        internal static HashSet<string> CollectHarvestCarrierLine(
            RecordingTree tree, IList<string> arrivalRecordingIds, double lastDockUT)
        {
            var line = new HashSet<string>(StringComparer.Ordinal);
            HashSet<string> flippedWindowIds = RouteAnalysisEngine.CollectFlippedWindowIds(tree);
            for (int i = 0; i < arrivalRecordingIds.Count; i++)
            {
                Recording arrival = FindRecording(tree, arrivalRecordingIds[i]);
                if (arrival == null)
                    continue;
                RouteConnectionWindow window = null;
                if (arrival.RouteConnectionWindows != null)
                {
                    for (int w = 0; w < arrival.RouteConnectionWindows.Count; w++)
                    {
                        RouteConnectionWindow c = arrival.RouteConnectionWindows[w];
                        if (c == null)
                            continue;
                        if (window == null
                            || Math.Abs(c.DockUT - lastDockUT) < Math.Abs(window.DockUT - lastDockUT))
                            window = c;
                    }
                }
                line.UnionWith(RouteHarvestAnalysis.CollectCarrierLineIds(tree, arrival,
                    RouteHarvestAnalysis.ToScopeSet(IsFlipped(window, flippedWindowIds)
                        ? window.EndpointPartPersistentIds
                        : window?.TransportPartPersistentIds), out string stopReason));
                ParsekLog.Verbose(Tag,
                    $"CollectHarvestCarrierLine: tree={tree.Id ?? "<null>"} arrival={arrival.RecordingId} " +
                    $"window={window?.WindowId ?? "<none>"} legs={line.Count.ToString(CultureInfo.InvariantCulture)} " +
                    $"stop={stopReason ?? "first-leg"}");
            }
            return line;
        }

        // The owner lines of the selectable intervals alive at the mining start
        // whose head leg is on the transport's own line; candidates counts those intervals.
        private static void CollectHarvestCarrierOwners(
            MissionCompositionNode node, double boundary, HashSet<string> onTheWay,
            HashSet<string> depotLineKeys, HashSet<string> carrierOwners, ref int candidates)
        {
            if (node == null)
                return;
            if (node.IsSelectable && !string.IsNullOrEmpty(node.HeadLegId)
                && !string.IsNullOrEmpty(node.OwnerHeadId)
                && node.StartUT < boundary && node.TimingEndUT > boundary
                && onTheWay.Contains(StripSegMarker(node.HeadLegId))
                && !depotLineKeys.Contains(node.HeadLegId))
            {
                carrierOwners.Add(node.OwnerHeadId);
                candidates++;
            }
            for (int i = 0; i < node.Children.Count; i++)
                CollectHarvestCarrierOwners(node.Children[i], boundary, onTheWay, depotLineKeys, carrierOwners,
                    ref candidates);
        }

        // The owner lines of the selectable intervals that begin at the start
        // undock (within [minStartUT .. maxStartUT]) and are not its depot-side
        // offshoot: the cargo carrier's line.
        private static void CollectCarrierOwners(
            MissionCompositionNode node, double minStartUT, double maxStartUT,
            HashSet<string> originUndockChildLegIds, HashSet<string> depotLineKeys, HashSet<string> carrierOwners)
        {
            if (node == null)
                return;
            if (node.IsSelectable && !string.IsNullOrEmpty(node.HeadLegId)
                && !string.IsNullOrEmpty(node.OwnerHeadId)
                && node.StartUT >= minStartUT && node.StartUT <= maxStartUT
                && !RootsAtUndockChild(node.HeadLegId, originUndockChildLegIds)
                && !depotLineKeys.Contains(node.HeadLegId))
            {
                carrierOwners.Add(node.OwnerHeadId);
            }
            for (int i = 0; i < node.Children.Count; i++)
                CollectCarrierOwners(node.Children[i], minStartUT, maxStartUT, originUndockChildLegIds,
                    depotLineKeys, carrierOwners);
        }

        /// <summary>
        /// The depot offshoots inside a trimmed loop's span, read from the tree alone
        /// (never from the stops the provenance clamp kept, so a stop the clamp drops,
        /// where the transport still docks in the recording, is cut the same way as a
        /// kept one): for every Undock branch point after <paramref name="afterUT"/>
        /// and before <paramref name="lastDockUT"/>, its children that are not on the
        /// transporter's line (<see cref="ResolveTransporterLine"/>: the transport's own
        /// ancestry of the Dock branch point at the last dock) and every recording below
        /// them that does not rejoin that line. An undock with more than one child on the
        /// line (an unresolved merge put a depot's leg on it) cannot be told apart: its
        /// depot side is not cut and it counts in <paramref name="ambiguousUndocks"/>,
        /// on which the builder refuses.
        /// <paramref name="offshootLegIds"/> holds those recordings (an interval
        /// headed by one, or by a <c>/segN</c> / <c>@dockM</c> key of one, is an
        /// offshoot); <paramref name="stationLineKeys"/> holds the keys of every
        /// selectable interval, starting at or after its undock, of a through-line
        /// one of them belongs to (PR #3177's shape: when the docked recording keeps
        /// the station's identity, the station's leg after the undock is a
        /// <c>/segN</c> interval of the docked recording's line). With no Dock branch
        /// point at the last dock the transporter's line is unknown and every child
        /// counts (the carrier-owner check then keeps the transporter's own line).
        /// The line keys run to the line's end, so they also name the intervals in which the
        /// transport is docked to that station again; the callers keep those
        /// (<see cref="KeepTransportIntervals"/>).
        /// Returns the number of undocks that contributed. Pure.
        /// </summary>
        internal static int CollectSpanOffshoots(
            RecordingTree tree, MissionStructure structure, List<MissionCompositionNode> roots,
            double afterUT, double lastDockUT,
            out HashSet<string> offshootLegIds, out HashSet<string> stationLineKeys,
            out int ambiguousUndocks)
        {
            offshootLegIds = new HashSet<string>(StringComparer.Ordinal);
            stationLineKeys = new HashSet<string>(StringComparer.Ordinal);
            ambiguousUndocks = 0;
            if (tree?.BranchPoints == null || tree.Recordings == null
                || double.IsNaN(afterUT) || double.IsNaN(lastDockUT) || double.IsInfinity(lastDockUT))
                return 0;

            HashSet<string> transporterLine = ResolveTransporterLine(tree, lastDockUT, out _);

            var legsByUndock = new List<KeyValuePair<double, HashSet<string>>>();
            for (int i = 0; i < tree.BranchPoints.Count; i++)
            {
                BranchPoint bp = tree.BranchPoints[i];
                if (bp == null || bp.Type != BranchPointType.Undock || bp.ChildRecordingIds == null
                    || !(bp.UT > afterUT) || !(bp.UT < lastDockUT - BoundaryEpsilonSeconds))
                    continue;
                if (transporterLine != null && CountOnLine(bp.ChildRecordingIds, transporterLine) > 1)
                    ambiguousUndocks++;
                var legs = new HashSet<string>(StringComparer.Ordinal);
                for (int c = 0; c < bp.ChildRecordingIds.Count; c++)
                {
                    string childId = bp.ChildRecordingIds[c];
                    if (string.IsNullOrEmpty(childId)
                        || (transporterLine != null && transporterLine.Contains(childId)))
                        continue;
                    CollectOffshootDescendants(tree, childId, transporterLine, legs);
                }
                if (legs.Count == 0)
                    continue;
                offshootLegIds.UnionWith(legs);
                legsByUndock.Add(new KeyValuePair<double, HashSet<string>>(bp.UT, legs));
            }

            // Through-lines are only read when a station leg's undock exists, and only
            // when the transporter's line is known (with every child counted, the
            // transporter's own line would hold one).
            if (legsByUndock.Count > 0 && transporterLine != null && structure != null && roots != null)
            {
                MissionThroughLineView view = MissionThroughLineBuilder.Build(structure);
                if (view != null)
                {
                    for (int k = 0; k < legsByUndock.Count; k++)
                        CollectLineKeysHoldingLegs(view, roots, legsByUndock[k].Value,
                            legsByUndock[k].Key - BoundaryEpsilonSeconds, stationLineKeys);
                }
            }
            return legsByUndock.Count;
        }

        // The keys of every selectable interval, starting at or after fromUT, of a
        // through-line one of legIds belongs to.
        private static void CollectLineKeysHoldingLegs(
            MissionThroughLineView view, List<MissionCompositionNode> roots, HashSet<string> legIds,
            double fromUT, HashSet<string> into)
        {
            HashSet<string> heads = LineHeadsHoldingLegs(view, legIds);
            for (int r = 0; r < roots.Count; r++)
                CollectStationLineKeys(roots[r], heads, fromUT, into);
        }

        /// <summary>
        /// Moves out of <paramref name="depotLineKeys"/> into <paramref name="transportKeys"/> the
        /// keys of every interval that draws the transport before the last dock: when the merged
        /// stack keeps the station's identity, a line holds the station's legs and, after a
        /// re-dock, the ship docked to it (and flying on, when a later stack kept the ship's).
        /// The intervals split at every dock and undock, so each is one or the other. A leg is an
        /// interval's when they share more than half of the shorter one: an edge sits at the
        /// peeled child's first sample, a frame or two off the leg it ends. Only for a transporter's
        /// line without unresolved merges, which would hold depot legs too. Pure.
        /// </summary>
        private static void KeepTransportIntervals(
            RecordingTree tree, List<MissionCompositionNode> roots, HashSet<string> transporterLine,
            double lastDockUT, HashSet<string> depotLineKeys, HashSet<string> transportKeys)
        {
            if (transporterLine == null || depotLineKeys.Count == 0)
                return;
            var pending = new Stack<MissionCompositionNode>(roots);
            while (pending.Count > 0)
            {
                MissionCompositionNode node = pending.Pop();
                if (node == null)
                    continue;
                for (int i = 0; i < node.Children.Count; i++)
                    pending.Push(node.Children[i]);
                if (node.RunLegIds == null || node.HeadLegId == null || !depotLineKeys.Contains(node.HeadLegId))
                    continue;
                for (int i = 0; i < node.RunLegIds.Count; i++)
                {
                    string id = node.RunLegIds[i];
                    Recording rec = transporterLine.Contains(id ?? "") ? FindRecording(tree, id) : null;
                    if (rec == null || !(rec.StartUT < lastDockUT - BoundaryEpsilonSeconds))
                        continue;
                    double shared = Math.Min(rec.EndUT, node.EndUT) - Math.Max(rec.StartUT, node.StartUT);
                    if (shared > 0.5 * Math.Min(rec.EndUT - rec.StartUT, node.EndUT - node.StartUT))
                    {
                        depotLineKeys.Remove(node.HeadLegId);
                        transportKeys.Add(node.HeadLegId);
                        break;
                    }
                }
            }
        }

        /// <summary>
        /// The transporter's own line: the recordings on the way to the Dock (or Board)
        /// branch point at <paramref name="lastDockUT"/> (chain predecessors and parent
        /// branch points, transitively) and that branch point's children, where a depot
        /// leg that docks back in at the last dock rejoins the line. At a Dock with several
        /// parents (a merge with a background vessel of the tree, <c>CreateMergeBranch</c>)
        /// only the transport's parent is followed: the one parent whose vessel is not the
        /// dock's target (<see cref="BranchPoint.TargetVesselPersistentId"/>), so a depot
        /// the transport docks back into does not pull the depot's own legs onto the line.
        /// When that does not single one parent out, every parent is followed and the dock
        /// counts in <paramref name="unresolvedMerges"/>; the callers then refuse to tell
        /// an undock's children apart where more than one of them is on the line. A dock
        /// flown from the station's half (<see cref="RouteAnalysisEngine.CollectFlippedWindowIds"/>)
        /// names the transport as its target, so there the target's parent is followed. Null
        /// when there is no such branch point. Pure.
        /// </summary>
        private static HashSet<string> ResolveTransporterLine(
            RecordingTree tree, double lastDockUT, out int unresolvedMerges)
        {
            unresolvedMerges = 0;
            if (tree?.BranchPoints == null || tree.Recordings == null
                || double.IsNaN(lastDockUT) || double.IsInfinity(lastDockUT))
                return null;
            BranchPoint lastDock = FindDockBranchPoint(tree, lastDockUT);
            if (lastDock == null)
                return null;

            HashSet<string> flippedWindowIds = RouteAnalysisEngine.CollectFlippedWindowIds(tree);
            var line = new HashSet<string>(StringComparer.Ordinal);
            var stack = new Stack<string>();
            PushTransportParents(tree, lastDock, stack, flippedWindowIds, ref unresolvedMerges);
            while (stack.Count > 0)
            {
                string id = stack.Pop();
                if (!line.Add(id))
                    continue;
                Recording rec = FindRecording(tree, id);
                if (rec == null)
                    continue;
                Recording prev = FindChainPredecessor(tree, rec);
                if (prev != null && !string.IsNullOrEmpty(prev.RecordingId))
                    stack.Push(prev.RecordingId);
                BranchPoint bp = FindParentBranchPoint(tree, rec);
                if (bp != null)
                    PushTransportParents(tree, bp, stack, flippedWindowIds, ref unresolvedMerges);
            }
            if (lastDock.ChildRecordingIds != null)
            {
                for (int c = 0; c < lastDock.ChildRecordingIds.Count; c++)
                    if (!string.IsNullOrEmpty(lastDock.ChildRecordingIds[c]))
                        line.Add(lastDock.ChildRecordingIds[c]);
            }
            return line;
        }

        // The parents of bp the transporter's line follows: at a Dock with several parents,
        // the one whose vessel is not the dock target; otherwise (or when the target does
        // not single one out, counted as unresolved) every parent.
        private static void PushTransportParents(
            RecordingTree tree, BranchPoint bp, Stack<string> stack, HashSet<string> flippedWindowIds,
            ref int unresolvedMerges)
        {
            if (bp?.ParentRecordingIds == null)
                return;
            int parents = 0;
            for (int p = 0; p < bp.ParentRecordingIds.Count; p++)
                if (!string.IsNullOrEmpty(bp.ParentRecordingIds[p])) parents++;
            if (parents > 1 && bp.Type == BranchPointType.Dock)
            {
                string transport = null;
                int candidates = 0;
                if (bp.TargetVesselPersistentId != 0u)
                {
                    bool transportIsTarget = IsFlippedDock(tree, bp, flippedWindowIds);
                    for (int p = 0; p < bp.ParentRecordingIds.Count; p++)
                    {
                        string id = bp.ParentRecordingIds[p];
                        if (string.IsNullOrEmpty(id))
                            continue;
                        Recording rec = FindRecording(tree, id);
                        bool isTarget = rec != null && rec.VesselPersistentId == bp.TargetVesselPersistentId;
                        if (isTarget != transportIsTarget)
                            continue;
                        transport = id;
                        candidates++;
                    }
                }
                if (candidates == 1)
                {
                    stack.Push(transport);
                    return;
                }
                unresolvedMerges++;
            }
            for (int p = 0; p < bp.ParentRecordingIds.Count; p++)
                if (!string.IsNullOrEmpty(bp.ParentRecordingIds[p])) stack.Push(bp.ParentRecordingIds[p]);
        }

        // How many of ids are on the transporter's line.
        private static int CountOnLine(IEnumerable<string> ids, HashSet<string> line)
        {
            int count = 0;
            if (ids == null || line == null)
                return count;
            foreach (string id in ids)
                if (!string.IsNullOrEmpty(id) && line.Contains(id)) count++;
            return count;
        }

        /// <summary>
        /// The depot side of every Undock branch point in
        /// <c>[fromUT .. toUT]</c>: the keys of every selectable interval, starting at or
        /// after that undock, of a through-line that holds a child off
        /// <paramref name="transporterLine"/> or a recording below one that does not
        /// rejoin it. When the docked recording keeps the depot's identity, that is a
        /// <c>/segN</c> interval of the line the transport flew in on; otherwise the
        /// depot's own peeled line. An undock with more than one child on the line cannot
        /// be told apart (an unresolved merge put the depot's leg on it): it contributes
        /// nothing and counts in <paramref name="ambiguousUndocks"/>. Returns the number
        /// of undocks that contributed. Pure.
        /// </summary>
        private static int CollectDepotLineKeys(
            RecordingTree tree, MissionStructure structure, List<MissionCompositionNode> roots,
            HashSet<string> transporterLine, double fromUT, double toUT, HashSet<string> into,
            out int ambiguousUndocks)
        {
            ambiguousUndocks = 0;
            if (tree?.BranchPoints == null || transporterLine == null || structure == null || roots == null)
                return 0;
            MissionThroughLineView view = null;
            int undocks = 0;
            for (int i = 0; i < tree.BranchPoints.Count; i++)
            {
                BranchPoint bp = tree.BranchPoints[i];
                if (bp == null || bp.Type != BranchPointType.Undock || bp.ChildRecordingIds == null
                    || !(bp.UT >= fromUT) || !(bp.UT <= toUT))
                    continue;
                if (CountOnLine(bp.ChildRecordingIds, transporterLine) > 1)
                {
                    ambiguousUndocks++;
                    continue;
                }
                var legs = new HashSet<string>(StringComparer.Ordinal);
                for (int c = 0; c < bp.ChildRecordingIds.Count; c++)
                {
                    string childId = bp.ChildRecordingIds[c];
                    if (!string.IsNullOrEmpty(childId) && !transporterLine.Contains(childId))
                        CollectOffshootDescendants(tree, childId, transporterLine, legs);
                }
                if (legs.Count == 0)
                    continue;
                if (view == null)
                    view = MissionThroughLineBuilder.Build(structure);
                if (view == null)
                    return undocks;
                CollectLineKeysHoldingLegs(view, roots, legs, bp.UT - BoundaryEpsilonSeconds, into);
                undocks++;
            }
            return undocks;
        }

        // rootId and every recording below it (chain successors, child branch points),
        // stopping at any recording on the transporter's line (a later dock back into it).
        private static void CollectOffshootDescendants(
            RecordingTree tree, string rootId, HashSet<string> transporterLine, HashSet<string> into)
        {
            var stack = new Stack<string>();
            stack.Push(rootId);
            while (stack.Count > 0)
            {
                string id = stack.Pop();
                if (string.IsNullOrEmpty(id) || (transporterLine != null && transporterLine.Contains(id))
                    || !into.Add(id))
                    continue;
                Recording rec = FindRecording(tree, id);
                if (rec == null)
                    continue;
                Recording next = FindChainSuccessor(tree, rec);
                if (next != null && !string.IsNullOrEmpty(next.RecordingId))
                    stack.Push(next.RecordingId);
                BranchPoint bp = FindChildBranchPoint(tree, rec);
                if (bp?.ChildRecordingIds != null)
                {
                    for (int c = 0; c < bp.ChildRecordingIds.Count; c++)
                        stack.Push(bp.ChildRecordingIds[c]);
                }
            }
        }

        // Excludes the intervals of a non-carrier owner line that began before
        // the start, and the intermediate depot offshoots, each with everything
        // below it until a carrier interval, or one the transport is docked in
        // again (transportKeys), resumes the walk.
        private static void WalkAndClassifyStopStart(
            MissionCompositionNode node, double boundary, HashSet<string> carrierOwners,
            HashSet<string> offshootLegIds, HashSet<string> stationLineKeys, HashSet<string> transportKeys,
            bool inheritedExcluded,
            HashSet<string> excluded, ref int scanned, ref int preStart, ref int offshoots)
        {
            if (node == null)
                return;

            bool childExcluded = inheritedExcluded;
            if (node.IsSelectable && !string.IsNullOrEmpty(node.HeadLegId)
                && !string.IsNullOrEmpty(node.OwnerHeadId))
            {
                scanned++;
                if (transportKeys.Contains(node.HeadLegId))
                {
                    childExcluded = false;
                }
                else if (stationLineKeys.Contains(node.HeadLegId))
                {
                    // A station leg that continues the docked recording's line: when the
                    // transport flew into that dock on the carrier line, the line follows
                    // the station's identity out of the undock, so the carrier check
                    // below would keep it.
                    excluded.Add(node.HeadLegId);
                    offshoots++;
                    childExcluded = true;
                }
                else if (carrierOwners.Contains(node.OwnerHeadId))
                {
                    childExcluded = false;
                }
                else if (inheritedExcluded || node.StartUT < boundary)
                {
                    excluded.Add(node.HeadLegId);
                    preStart++;
                    childExcluded = true;
                }
                else if (RootsAtUndockChild(node.HeadLegId, offshootLegIds))
                {
                    excluded.Add(node.HeadLegId);
                    offshoots++;
                    childExcluded = true;
                }
                else
                {
                    childExcluded = false;
                }
            }

            for (int i = 0; i < node.Children.Count; i++)
            {
                WalkAndClassifyStopStart(node.Children[i], boundary, carrierOwners, offshootLegIds,
                    stationLineKeys, transportKeys, childExcluded, excluded, ref scanned, ref preStart, ref offshoots);
            }
        }

        private static List<string> SortedOrdinal(HashSet<string> set)
        {
            var list = new List<string>(set);
            list.Sort(StringComparer.Ordinal);
            return list;
        }

        /// <summary>
        /// How far past the origin undock UT an origin-undock child's StartUT may
        /// sit and still be read as the same undock edge. Equal to
        /// <c>RouteBuilder.OriginSpanMatchToleranceSeconds</c>, the span check the
        /// trimmed selection must pass.
        /// </summary>
        internal const double OriginUndockEdgeSlackSeconds = 1.0;

        /// <summary>
        /// The UT of the composition's origin-undock edge: the latest StartUT of
        /// an origin-undock child that lies in
        /// <c>[segmentStartUT .. segmentStartUT + OriginUndockEdgeSlackSeconds]</c>,
        /// else <paramref name="segmentStartUT"/>. Pure.
        /// </summary>
        internal static double ResolveOriginUndockEdgeUT(
            RecordingTree tree, HashSet<string> originUndockChildLegIds, double segmentStartUT)
        {
            double edgeUT = segmentStartUT;
            if (tree == null || tree.Recordings == null || originUndockChildLegIds == null)
                return edgeUT;
            foreach (string id in originUndockChildLegIds)
            {
                if (!tree.Recordings.TryGetValue(id, out Recording child) || child == null)
                    continue;
                double start = child.StartUT;
                if (double.IsNaN(start) || double.IsInfinity(start))
                    continue;
                if (start > edgeUT && start <= segmentStartUT + OriginUndockEdgeSlackSeconds)
                    edgeUT = start;
            }
            return edgeUT;
        }

        /// <summary>
        /// (M-MIS-5 P2b) Derives the selection's TIMING span — the min included
        /// StartUT / max included recorded end (a predicted tail is drawn, not
        /// timed: owner ruling 2026-11-24) across every selectable composition
        /// interval whose key is NOT in <paramref name="excludedKeys"/> — the same
        /// quantities <c>MissionLoopUnitBuilder</c> later derives from the trimmed
        /// member windows. Pure. Used by RouteBuilder's fail-closed span check on
        /// the mid-tree docked-origin path (a selection whose span does not come
        /// out as <c>[originUndock .. lastDock]</c> rejects instead of building a
        /// wrong-span route). Returns false when the tree yields no composition or
        /// no interval is included.
        /// </summary>
        internal static bool TryComputeSelectionSpan(
            RecordingTree tree, HashSet<string> excludedKeys,
            out double spanStartUT, out double spanEndUT)
        {
            spanStartUT = double.PositiveInfinity;
            spanEndUT = double.NegativeInfinity;

            if (tree == null)
                return false;

            MissionStructure structure = MissionStructureBuilder.Build(tree);
            List<MissionCompositionNode> roots = MissionCompositionBuilder.Build(structure);
            if (roots == null || roots.Count == 0)
                return false;

            double minStart = double.PositiveInfinity;
            double maxEnd = double.NegativeInfinity;
            int included = 0;
            for (int i = 0; i < roots.Count; i++)
                AccumulateSelectionSpan(roots[i], excludedKeys, ref minStart, ref maxEnd, ref included);

            if (included == 0 || double.IsInfinity(minStart) || double.IsInfinity(maxEnd))
                return false;

            spanStartUT = minStart;
            spanEndUT = maxEnd;
            return true;
        }

        private static void AccumulateSelectionSpan(
            MissionCompositionNode node, HashSet<string> excludedKeys,
            ref double minStart, ref double maxEnd, ref int included)
        {
            if (node == null)
                return;

            if (node.IsSelectable && !string.IsNullOrEmpty(node.HeadLegId)
                && !string.IsNullOrEmpty(node.OwnerHeadId)
                && (excludedKeys == null || !excludedKeys.Contains(node.HeadLegId)))
            {
                included++;
                if (node.StartUT < minStart) minStart = node.StartUT;
                if (node.TimingEndUT > maxEnd) maxEnd = node.TimingEndUT;
            }

            for (int i = 0; i < node.Children.Count; i++)
                AccumulateSelectionSpan(node.Children[i], excludedKeys, ref minStart, ref maxEnd, ref included);
        }

        /// <summary>
        /// (must-fix #3) Derives the set of underlying recording ids in the route's
        /// rendered <c>[launchUT .. segmentEndUT]</c> member window — every recording
        /// that backs a KEPT (non-excluded) selectable composition interval. On a
        /// multi-recording flight this is MORE than the single dock-child leaf, so
        /// the route widens <c>RecordingIds</c> / <c>SourceRefs</c> to cover the
        /// whole rendered path (one <c>RouteSourceRef</c> per member) and
        /// <c>RouteStore.RevalidateSources</c> tracks the whole path, not just the
        /// leaf. Pure; uses the SAME composition walk as
        /// <see cref="ComputeExcludedIntervalKeys"/>.
        /// </summary>
        /// <param name="tree">Source recording tree (read-only).</param>
        /// <param name="segmentEndUT">End of the route segment. Single-stop v0: the
        /// recorded DOCK UT (the docked combined-vessel stretch is excluded). N-stop
        /// (M4a): the LAST stop's dock UT. Since M-MIS-5 the dock is itself an
        /// interval boundary, so the member set covers the <c>[launch .. last dock]</c>
        /// rendered path including the intermediate-undock survivor; the dock-merged
        /// combined leg starts AT the dock and drops out of the kept set (RouteBuilder
        /// adds the dock-child leaf ref separately as the delivery-binding carrier).</param>
        /// <param name="launchUT">Start of the route segment (tree ROOT launch UT).</param>
        /// <returns>
        /// Member recording ids for the kept intervals. On any guard failure (the
        /// same guards as <see cref="ComputeExcludedIntervalKeys"/>) returns the
        /// tree root recording id alone (honest minimal fallback) when resolvable,
        /// else an empty set — the caller falls back to the leaf in that case.
        /// </returns>
        internal static HashSet<string> ComputeMemberRecordingIds(
            RecordingTree tree, double segmentEndUT, double launchUT)
        {
            var members = new HashSet<string>();
            var ic = CultureInfo.InvariantCulture;

            if (tree == null)
            {
                ParsekLog.Verbose(Tag,
                    "ComputeMemberRecordingIds: tree=<null> -> empty");
                return members;
            }

            // Mirror the guards in ComputeExcludedIntervalKeys: a malformed window
            // renders the whole segment, so the member set is "every recording id".
            bool malformed = double.IsNaN(segmentEndUT) || double.IsNaN(launchUT)
                || segmentEndUT <= launchUT;

            MissionStructure structure = MissionStructureBuilder.Build(tree);
            List<MissionCompositionNode> roots = MissionCompositionBuilder.Build(structure);
            if (roots == null || roots.Count == 0)
            {
                // No composition (single-leg / unstructured tree). Fall back to the
                // root recording id, or every recording id when even that is unset.
                AddRootOrAllRecordingIds(tree, members);
                ParsekLog.Verbose(Tag,
                    $"ComputeMemberRecordingIds: no composition roots tree={tree.Id ?? "<null>"} " +
                    $"-> members={members.Count.ToString(ic)} (fallback)");
                return members;
            }

            if (malformed)
            {
                // Whole-segment render: every selectable interval's recording id.
                int allCount = 0;
                for (int i = 0; i < roots.Count; i++)
                    CollectMemberRecordingIds(roots[i], collectAll: true,
                        undockChildLegIds: null, boundary: 0.0, members: members, ref allCount);
                if (members.Count == 0)
                    AddRootOrAllRecordingIds(tree, members);
                ParsekLog.Verbose(Tag,
                    $"ComputeMemberRecordingIds: malformed window tree={tree.Id ?? "<null>"} " +
                    $"segmentEndUT={segmentEndUT.ToString("R", ic)} launchUT={launchUT.ToString("R", ic)} " +
                    $"-> members={members.Count.ToString(ic)} (whole segment)");
                return members;
            }

            var undockChildLegIds = CollectUndockChildLegIdsFrom(tree, segmentEndUT, segmentEndUT - BoundaryEpsilonSeconds);
            double boundary = segmentEndUT - BoundaryEpsilonSeconds;
            int kept = 0;
            for (int i = 0; i < roots.Count; i++)
                CollectMemberRecordingIds(roots[i], collectAll: false,
                    undockChildLegIds: undockChildLegIds, boundary: boundary,
                    members: members, ref kept);

            if (members.Count == 0)
                AddRootOrAllRecordingIds(tree, members);

            ParsekLog.Verbose(Tag,
                $"ComputeMemberRecordingIds: tree={tree.Id ?? "<null>"} " +
                $"segmentEndUT={segmentEndUT.ToString("R", ic)} launchUT={launchUT.ToString("R", ic)} " +
                $"keptIntervals={kept.ToString(ic)} members={members.Count.ToString(ic)}");
            return members;
        }

        // Recursively collects the underlying recording id of each KEPT selectable
        // node (or every selectable node when collectAll). The HeadLegId resolves
        // to a real recording id via the "/seg" prefix strip.
        private static void CollectMemberRecordingIds(
            MissionCompositionNode node, bool collectAll, HashSet<string> undockChildLegIds,
            double boundary, HashSet<string> members, ref int counter)
        {
            if (node == null)
                return;

            if (node.IsSelectable && !string.IsNullOrEmpty(node.HeadLegId)
                && !string.IsNullOrEmpty(node.OwnerHeadId))
            {
                bool postUndock = !collectAll &&
                    (node.StartUT >= boundary
                     || RootsAtUndockChild(node.HeadLegId, undockChildLegIds));
                if (collectAll || !postUndock)
                {
                    string recId = StripSegMarker(node.HeadLegId);
                    if (!string.IsNullOrEmpty(recId) && members.Add(recId))
                        counter++;
                }
            }

            for (int i = 0; i < node.Children.Count; i++)
                CollectMemberRecordingIds(node.Children[i], collectAll, undockChildLegIds,
                    boundary, members, ref counter);
        }

        // The bare recording id behind a composition HeadLegId: strip the synthetic
        // "<realLegId>/segN" suffix MissionCompositionBuilder mints for the 2nd+
        // structural interval of one vessel, and (M-MIS-5, R3) the "@dockM" suffix a
        // dock/board sub-interval carries. A sub-interval of a non-first structural
        // interval keys as "<realLegId>/segN@dockM" (the "/seg" strip covers it); a
        // sub-interval of the BARE-HEAD interval keys as "<realLegId>@dockM" with no
        // "/seg" marker, so the "@dock" strip is LOAD-BEARING for the M-MIS-9 prong-1
        // base-id rule (without it every bare-head @dock key would misclassify as an
        // unknown base and be wrongly auto-excluded). Internal for direct tests.
        internal static string StripSegMarker(string headLegId)
        {
            if (string.IsNullOrEmpty(headLegId))
                return headLegId;
            int segMarker = headLegId.IndexOf("/seg", StringComparison.Ordinal);
            if (segMarker > 0)
                return headLegId.Substring(0, segMarker);
            int dockMarker = headLegId.IndexOf("@dock", StringComparison.Ordinal);
            return dockMarker > 0 ? headLegId.Substring(0, dockMarker) : headLegId;
        }

        // Fallback member set: the root recording id when resolvable, else every
        // recording id in the tree (honest "we cannot trim, render everything").
        private static void AddRootOrAllRecordingIds(RecordingTree tree, HashSet<string> members)
        {
            if (tree?.Recordings == null)
                return;
            if (!string.IsNullOrEmpty(tree.RootRecordingId)
                && tree.Recordings.ContainsKey(tree.RootRecordingId))
            {
                members.Add(tree.RootRecordingId);
                return;
            }
            foreach (string id in tree.Recordings.Keys)
                if (!string.IsNullOrEmpty(id))
                    members.Add(id);
        }

        /// <summary>
        /// (M-MIS-9) Derives the set of composition-interval keys to auto-exclude
        /// so the backing selection stays frozen to the creation-time member set
        /// against post-creation branches (a re-fly fork or a switch-fly
        /// continuation landing on the backing tree outside the member path).
        /// Pure. Two prongs, unioned:
        /// <list type="number">
        ///   <item><b>Base-id rule:</b> keys whose BASE recording id was NOT
        ///   known at creation are excluded. Known base ids are
        ///   <c>route.SourceRefs[].RecordingId</c> UNION the base leg ids of
        ///   <c>route.ExcludedIntervalKeys</c> (the synthetic <c>"/segN"</c>
        ///   marker stripped via <see cref="StripSegMarker"/>, the same way
        ///   <c>MissionCompositionBuilder</c> encodes it). A NEW <c>"/segN"</c>
        ///   re-peel of a known member recording stays included.</item>
        ///   <item><b>UT end-trim:</b> composition keys are POSITIONAL
        ///   (<c>"&lt;head&gt;/segN"</c> over the sorted structural-peel edge
        ///   list), so the creation-time excluded set freezes key STRINGS, not
        ///   UT windows. Growth that adds a peel edge on a member /
        ///   excluded-base through-line (an undock during a switch-fly
        ///   continuation, or a re-fly fork rooted mid-recording in the excluded
        ///   subtree) renumbers / mints base-KNOWN tail keys past the
        ///   creation-time index range, which the base-id rule alone would
        ///   include. So the creation-time trim is re-derived against the
        ///   CURRENT tree via <see cref="ComputeExcludedIntervalKeys"/> using
        ///   the persisted <c>route.RecordedDockUT</c> and the current tree
        ///   root's launch UT: any selectable interval starting at/after
        ///   <c>RecordedDockUT - BoundaryEpsilonSeconds</c> is excluded
        ///   regardless of its key string. Keys already in the creation-time
        ///   excluded set are filtered out so the returned set is genuinely NEW
        ///   exclusions only.</item>
        /// </list>
        /// </summary>
        /// <param name="tree">Current backing tree (read-only).</param>
        /// <param name="route">The route whose creation-time member set anchors the freeze.</param>
        /// <returns>
        /// Interval keys to auto-exclude. Empty on any guard failure (null tree /
        /// route, no composition roots), ALWAYS empty when
        /// <c>route.ExcludedIntervalKeys</c> is empty (an empty creation-time
        /// excluded set is the honest whole-segment-fallback contract: creation
        /// could not trim, the whole segment renders, and freezing on top of it
        /// would guess at a member set the route never recorded), and ALWAYS
        /// empty when <c>route.SourceRefs</c> is null/empty (fail-open: without
        /// SourceRefs the known-base set would hold only excluded bases and the
        /// freeze would auto-exclude the member path itself).
        /// </returns>
        internal static HashSet<string> ComputeAutoExcludedNewIntervalKeys(
            RecordingTree tree, Route route)
        {
            var autoExcluded = new HashSet<string>();
            var ic = CultureInfo.InvariantCulture;

            if (tree == null || route == null)
            {
                ParsekLog.Verbose(Tag,
                    "ComputeAutoExcludedNewIntervalKeys: " +
                    $"tree={(tree == null ? "<null>" : tree.Id ?? "<null>")} " +
                    $"route={(route == null ? "<null>" : route.Id ?? "<no-id>")} " +
                    "-> empty (no derivation)");
                return autoExcluded;
            }
            if (route.ExcludedIntervalKeys == null || route.ExcludedIntervalKeys.Count == 0)
            {
                ParsekLog.Verbose(Tag,
                    $"ComputeAutoExcludedNewIntervalKeys: route={route.Id ?? "<no-id>"} " +
                    $"tree={tree.Id ?? "<null>"} excludedIntervalKeys=empty " +
                    "-> empty (honest whole-segment fallback preserved)");
                return autoExcluded;
            }
            // Fail-open: without SourceRefs the known-base set would hold only
            // the excluded keys' bases, so every member-path key would look
            // unknown and the freeze would auto-exclude the whole rendered
            // path. Derive nothing instead.
            if (route.SourceRefs == null || route.SourceRefs.Count == 0)
            {
                ParsekLog.Verbose(Tag,
                    $"ComputeAutoExcludedNewIntervalKeys: route={route.Id ?? "<no-id>"} " +
                    $"tree={tree.Id ?? "<null>"} sourceRefs=empty " +
                    "-> empty (fail-open, freeze would drop the member path)");
                return autoExcluded;
            }

            // Known-at-creation base recording ids: every SourceRef member UNION
            // the base leg ids of the creation-time excluded keys.
            var knownBaseIds = new HashSet<string>();
            for (int i = 0; i < route.SourceRefs.Count; i++)
            {
                string srefId = route.SourceRefs[i]?.RecordingId;
                if (!string.IsNullOrEmpty(srefId))
                    knownBaseIds.Add(srefId);
            }
            foreach (string key in route.ExcludedIntervalKeys)
            {
                string baseId = StripSegMarker(key);
                if (!string.IsNullOrEmpty(baseId))
                    knownBaseIds.Add(baseId);
            }

            // --- Build the composition pipeline (read-only Missions seam). ---
            MissionStructure structure = MissionStructureBuilder.Build(tree);
            List<MissionCompositionNode> roots = MissionCompositionBuilder.Build(structure);
            if (roots == null || roots.Count == 0)
            {
                ParsekLog.Verbose(Tag,
                    $"ComputeAutoExcludedNewIntervalKeys: no composition roots tree={tree.Id ?? "<null>"} " +
                    "-> empty (no derivation)");
                return autoExcluded;
            }

            // --- Prong 1: base-id rule (keys rooting at an unknown recording). ---
            int scanned = 0;
            int knownCount = 0;
            int autoExcludedCount = 0;
            for (int i = 0; i < roots.Count; i++)
            {
                WalkAndClassifyNewKeys(roots[i], knownBaseIds, autoExcluded,
                    ref scanned, ref knownCount, ref autoExcludedCount);
            }

            // --- Prong 2: UT end-trim re-derived against the CURRENT tree. ---
            // Immune to /segN renumbering: re-runs the creation-time derivation
            // with the persisted dock UT and the current tree root's launch UT,
            // so renumbered / minted base-known tail keys at/after the dock are
            // excluded regardless of their key string. Creation-time keys are
            // filtered so the derived set stays "NEW exclusions only".
            int utTrimAdded = 0;
            HashSet<string> utTrim = null;
            double rootLaunchUT = double.NaN;
            if (!string.IsNullOrEmpty(tree.RootRecordingId)
                && tree.Recordings != null
                && tree.Recordings.TryGetValue(tree.RootRecordingId, out Recording rootRec)
                && rootRec != null)
            {
                rootLaunchUT = rootRec.StartUT;
            }
            if (route.RecordedDockUT > 0.0 && !double.IsNaN(rootLaunchUT))
            {
                utTrim = ComputeExcludedIntervalKeys(tree, route.RecordedDockUT, rootLaunchUT);
                foreach (string key in utTrim)
                {
                    if (!route.ExcludedIntervalKeys.Contains(key) && autoExcluded.Add(key))
                        utTrimAdded++;
                }
            }
            else
            {
                ParsekLog.Verbose(Tag,
                    $"ComputeAutoExcludedNewIntervalKeys: route={route.Id ?? "<no-id>"} " +
                    $"tree={tree.Id ?? "<null>"} ut-trim skipped " +
                    $"(recordedDockUT={route.RecordedDockUT.ToString("R", ic)} " +
                    $"rootLaunchUT={rootLaunchUT.ToString("R", ic)})");
            }

            // --- Prong 2b (M-MIS-5 P2b): UT START-trim re-derived the same way. ---
            // Mid-tree docked-origin (shuttle) routes persist the origin undock UT;
            // renumbered / minted base-known keys BEFORE the origin are re-excluded
            // by UT regardless of their key string, mirroring the end trim above.
            // Every route without a persisted RecordedOriginUndockUT (all
            // launch-rooted routes) skips this prong — end-prong-only, byte-identical.
            // The builder's own rule (ComputeOriginStartExcludedIntervalKeys): a
            // stop start, and a Default start whose transport left the origin undock
            // as the peeled child, also re-derive their pre-start separations and
            // intermediate depot offshoots (plan-route-loop-start-choice.md 2.5).
            // The saved set is passed so a Default route built under the plain rule
            // before the peeled rule existed keeps the plain rule (savedRule=plain);
            // the keys the end trim cuts are left out of it, since a route built under
            // either rule cuts those and they tell the rules apart for neither.
            int startTrimAdded = 0;
            if (route.RecordedOriginUndockUT > 0.0)
            {
                var savedRuleKeys = new HashSet<string>(route.ExcludedIntervalKeys);
                if (utTrim != null)
                    savedRuleKeys.ExceptWith(utTrim);
                HashSet<string> startTrim = ComputeOriginStartExcludedIntervalKeys(
                    tree, route.RecordedOriginUndockUT, route.RecordedDockUT,
                    route.StartKind == RouteStartKind.Stop, out _, out _,
                    savedExcludedKeys: savedRuleKeys);
                foreach (string key in startTrim)
                {
                    if (!route.ExcludedIntervalKeys.Contains(key) && autoExcluded.Add(key))
                        startTrimAdded++;
                }
            }

            // Mining-site starts (plan 2.4) re-derive their start-side trim from
            // the persisted span floor; no other route has one.
            if (route.StartKind == RouteStartKind.Harvest && route.SpanStartFloorUT > 0.0)
            {
                HashSet<string> harvestStartTrim = ComputeHarvestStartExcludedIntervalKeys(
                    tree, route.SpanStartFloorUT, new List<string> { route.DockMemberRecordingId },
                    route.RecordedDockUT);
                foreach (string key in harvestStartTrim)
                {
                    if (!route.ExcludedIntervalKeys.Contains(key) && autoExcluded.Add(key))
                        startTrimAdded++;
                }
            }

            ParsekLog.Verbose(Tag,
                $"ComputeAutoExcludedNewIntervalKeys: route={route.Id ?? "<no-id>"} " +
                $"tree={tree.Id ?? "<null>"} scanned={scanned.ToString(ic)} " +
                $"known={knownCount.ToString(ic)} autoExcluded={autoExcludedCount.ToString(ic)} " +
                $"utTrimAdded={utTrimAdded.ToString(ic)} startTrimAdded={startTrimAdded.ToString(ic)} " +
                $"total={autoExcluded.Count.ToString(ic)} " +
                $"knownBases={knownBaseIds.Count.ToString(ic)}");
            return autoExcluded;
        }

        // Recursively classifies each selectable composition node against the
        // known-at-creation base-id set. A key whose base recording id is known
        // is NEVER auto-excluded (the base-id rule); only keys rooting at a
        // recording unknown at creation are collected.
        private static void WalkAndClassifyNewKeys(
            MissionCompositionNode node, HashSet<string> knownBaseIds, HashSet<string> autoExcluded,
            ref int scanned, ref int knownCount, ref int autoExcludedCount)
        {
            if (node == null)
                return;

            if (node.IsSelectable && !string.IsNullOrEmpty(node.HeadLegId)
                && !string.IsNullOrEmpty(node.OwnerHeadId))
            {
                scanned++;
                string baseId = StripSegMarker(node.HeadLegId);
                if (!string.IsNullOrEmpty(baseId) && knownBaseIds.Contains(baseId))
                {
                    knownCount++;
                }
                else
                {
                    autoExcluded.Add(node.HeadLegId);
                    autoExcludedCount++;
                }
            }

            for (int i = 0; i < node.Children.Count; i++)
            {
                WalkAndClassifyNewKeys(node.Children[i], knownBaseIds, autoExcluded,
                    ref scanned, ref knownCount, ref autoExcludedCount);
            }
        }

        // Recursively classifies each selectable composition node. An interval is
        // excluded (post-undock) when its start straddles to/after the undock
        // boundary OR it roots at a leg that separated at an undock branch point.
        private static void WalkAndClassify(
            MissionCompositionNode node, double boundary, HashSet<string> undockChildLegIds,
            HashSet<string> excluded, ref int scanned, ref int excludedCount, ref int keptCount)
        {
            if (node == null)
                return;

            if (node.IsSelectable && !string.IsNullOrEmpty(node.HeadLegId)
                && !string.IsNullOrEmpty(node.OwnerHeadId))
            {
                scanned++;
                bool postUndock = node.StartUT >= boundary
                    || RootsAtUndockChild(node.HeadLegId, undockChildLegIds);
                if (postUndock)
                {
                    excluded.Add(node.HeadLegId);
                    excludedCount++;
                }
                else
                {
                    keptCount++;
                }
            }

            for (int i = 0; i < node.Children.Count; i++)
            {
                WalkAndClassify(node.Children[i], boundary, undockChildLegIds, excluded,
                    ref scanned, ref excludedCount, ref keptCount);
            }
        }

        // (M-MIS-5 P2b) Start-side mirror of WalkAndClassify. An interval is
        // excluded (pre-origin) when its RECORDED part ENDS at/before the origin-undock boundary
        // (a dropped stage's predicted fall outliving the undock does not keep it)
        // OR it roots at a leg that separated at the ORIGIN undock branch point
        // (the depot-side offshoot, which starts AT the boundary and would evade
        // the EndUT rule).
        private static void WalkAndClassifyStart(
            MissionCompositionNode node, double boundary, HashSet<string> originUndockChildLegIds,
            HashSet<string> excluded, ref int scanned, ref int excludedCount, ref int keptCount)
        {
            if (node == null)
                return;

            if (node.IsSelectable && !string.IsNullOrEmpty(node.HeadLegId)
                && !string.IsNullOrEmpty(node.OwnerHeadId))
            {
                scanned++;
                bool preOrigin = node.TimingEndUT <= boundary
                    || RootsAtUndockChild(node.HeadLegId, originUndockChildLegIds);
                if (preOrigin)
                {
                    excluded.Add(node.HeadLegId);
                    excludedCount++;
                }
                else
                {
                    keptCount++;
                }
            }

            for (int i = 0; i < node.Children.Count; i++)
            {
                WalkAndClassifyStart(node.Children[i], boundary, originUndockChildLegIds, excluded,
                    ref scanned, ref excludedCount, ref keptCount);
            }
        }

        // A composition node's HeadLegId is either a real recording id or a synthetic
        // "<realHeadLegId>/segN" / "<realHeadLegId>@dockM" / "<realHeadLegId>/segN@dockM"
        // key (MissionCompositionBuilder.BuildNode mints "/segN" for the 2nd+ structural
        // interval of one vessel and "@dockM" for a dock/board sub-interval, M-MIS-5).
        // All root at the real leg before the first marker, so strip and test.
        private static bool RootsAtUndockChild(string headLegId, HashSet<string> undockChildLegIds)
        {
            if (undockChildLegIds.Count == 0)
                return false;
            if (undockChildLegIds.Contains(headLegId))
                return true;
            return undockChildLegIds.Contains(StripSegMarker(headLegId));
        }

        // The child recording ids of the Undock branch point nearest <paramref name="ut"/>
        // among those at or after <paramref name="earliestUT"/>: the survivor continuation
        // and the undocked offshoot. Empty when there is none.
        //
        // The end trim passes the route's last DOCK and accepts nothing before it. The
        // undock that ends the last stay comes after that dock, while the undock the last
        // hop started from comes before it and is the nearer of the two whenever the stay
        // is longer than the hop; cutting its children would cut the hop itself and leave
        // the last stop outside the loop. With no undock after the dock the StartUT
        // boundary in WalkAndClassify trims alone. The start trims pass the origin
        // window's UNDOCK UT, which is that branch point's own UT, with the edge slack.
        private static HashSet<string> CollectUndockChildLegIdsFrom(
            RecordingTree tree, double ut, double earliestUT)
        {
            var ids = new HashSet<string>();
            if (tree.BranchPoints == null)
                return ids;

            // Ties (exact-UT duplicates, which a well-formed tree should not have) keep
            // the first.
            BranchPoint terminal = null;
            double bestDelta = double.PositiveInfinity;
            for (int i = 0; i < tree.BranchPoints.Count; i++)
            {
                BranchPoint bp = tree.BranchPoints[i];
                if (bp == null || bp.Type != BranchPointType.Undock || bp.ChildRecordingIds == null
                    || !(bp.UT >= earliestUT))
                    continue;
                double delta = Math.Abs(bp.UT - ut);
                if (delta < bestDelta)
                {
                    bestDelta = delta;
                    terminal = bp;
                }
            }

            if (terminal == null)
                return ids;

            for (int c = 0; c < terminal.ChildRecordingIds.Count; c++)
            {
                string cid = terminal.ChildRecordingIds[c];
                if (!string.IsNullOrEmpty(cid))
                    ids.Add(cid);
            }
            return ids;
        }

        /// <summary>The id of <paramref name="route"/>'s backing mission:
        /// <c>&lt;routeId&gt;-backing</c> (the shape <c>StationLoopCancel.IsRouteBackingMissionId</c>
        /// reads). Pure.</summary>
        internal static string MissionIdFor(Route route)
        {
            return (route?.Id ?? "<no-id>") + "-backing";
        }

        /// <summary>
        /// Builds the on-demand, route-owned <see cref="Mission"/> for
        /// <paramref name="route"/>. The Mission is handed to
        /// <c>MissionLoopUnitBuilder.Build</c> as a one-element list and is NEVER
        /// inserted into <c>MissionStore</c> (which would prune / normalize it by
        /// tree and surface it as a player mission).
        /// </summary>
        /// <remarks>
        /// Copies the excluded interval keys into <see cref="Mission.ExcludedIntervalKeys"/>
        /// and unions in the (M-MIS-9)
        /// auto-excluded post-creation branch keys
        /// (<see cref="ComputeAutoExcludedNewIntervalKeys"/>, signature-gated and
        /// cached on the route) so a branch landing on the tree after creation
        /// never extends the rendered loop or the delivery span. Sets <c>LoopPlayback=true</c>,
        /// <c>LoopIntervalSeconds = route.DispatchInterval</c> (render cadence), the docked
        /// stays the loop leaves out (<see cref="ResolveStayCutPlan"/>),
        /// <c>LoopTimeUnit = Sec</c>, and <c>LoopAnchorUT = route.LoopAnchorUT</c>
        /// directly on the route-owned object — never via
        /// <c>MissionStore.SetLoopEnabled</c>, which mutates store siblings. The
        /// loop builder takes the phase anchor as <c>max(LoopAnchorUT, spanEndUT)</c>,
        /// so the route's anchor sets the loop clock's phase and the index space its
        /// cycle cursors count in. The stable derived id
        /// (<c>"&lt;routeId&gt;-backing"</c>) keeps logs greppable and feeds
        /// <c>BuildSignature</c> cache invalidation.
        /// </remarks>
        internal static Mission BuildMission(Route route, double currentUT)
        {
            if (route == null)
            {
                ParsekLog.Verbose(Tag, "BuildMission: route=<null> -> null");
                return null;
            }

            var ic = CultureInfo.InvariantCulture;
            string missionId = MissionIdFor(route);
            var mission = new Mission(missionId, route.BackingMissionTreeId, route.Name) { IsRouteOwned = true };

            int copied = 0;
            if (route.ExcludedIntervalKeys != null)
            {
                foreach (string key in route.ExcludedIntervalKeys)
                {
                    if (!string.IsNullOrEmpty(key))
                    {
                        mission.ExcludedIntervalKeys.Add(key);
                        copied++;
                    }
                }
            }

            // (M-MIS-9) Freeze the backing selection to creation-time members:
            // union the auto-excluded post-creation branch keys (signature-gated
            // derivation, cached on the route) into the synthesized mission so a
            // re-fly fork / switch-fly continuation landing outside the member
            // path never extends the rendered loop or the delivery span.
            int autoExcludedCount = 0;
            HashSet<string> autoExcluded = ResolveAutoExcludedNewIntervalKeys(route);
            if (autoExcluded != null)
            {
                foreach (string key in autoExcluded)
                {
                    if (!string.IsNullOrEmpty(key) && mission.ExcludedIntervalKeys.Add(key))
                        autoExcludedCount++;
                }
            }

            // Middle stops of a multi-stop route: the station's own leg after the transporter
            // undocks is not drawn, and the docked stretch draws only the transporter
            // (owner request 2026-12-12). A trimmed start's dropped stops are middle docks
            // too (todo ROUTE-LOOP-TRIM). Signature-gated and cached on the route.
            int stationLegKeys = 0;
            int hiddenPartRecordings = 0;
            if (route.SpanStartFloorUT > 0.0)
                mission.SpanStartFloorUT = route.SpanStartFloorUT;
            RouteIntermediateStopRender stopRender = ResolveIntermediateStopRender(route);
            if (stopRender != null)
            {
                foreach (string key in stopRender.ExcludedIntervalKeys)
                {
                    if (!string.IsNullOrEmpty(key) && mission.ExcludedIntervalKeys.Add(key))
                        stationLegKeys++;
                }
                if (stopRender.HiddenPartPidsByRecordingId.Count > 0)
                {
                    mission.RouteHiddenPartPidsByRecordingId = stopRender.HiddenPartPidsByRecordingId;
                    hiddenPartRecordings = stopRender.HiddenPartPidsByRecordingId.Count;
                }
                if (stopRender.HiddenLegRecordingIds.Count > 0)
                    mission.RouteHiddenRecordingIds = stopRender.HiddenLegRecordingIds;
            }

            // The stations themselves are the trip's, which the loop-unit build reads from the
            // recording (TripTiming); the route knows them too, from its cargo (KnownTripFor below).
            bool originStation = HasOrbitalOriginStation(route);
            RouteDestinationStation destination = ResolveDestinationStation(route);

            // A route between two orbiting stations runs the station ladder (lock plan 4.6): its
            // chain starts at the route's base, or at one derived from its cursors on the first
            // ladder build (an existing route switches at once, owner ruling Q5). A route from the ground
            // counts its launches the same way when its first stop is a station.
            bool fromGround = destination.Found && StationLadder.GroundLaunchesTurn && destination.StopIndex == 0
                && (route.IsKscOrigin || route.Origin.IsSurface);
            if (originStation && destination.Found)
            {
                CopyLadderChain(route, mission, currentUT);
            }
            else if (fromGround)
            {
                CopyLadderChain(route, mission, currentUT);
                mission.RouteLaunchesFromGround = true;
            }
            // A route to a moon may be timed by it (MoonTurn, MoonMeeting), also one that lands before
            // its station, and counts its launches the same way; on any other route nothing reads it.
            else if (!originStation)
                CopyLadderChain(route, mission, currentUT);

            // The docked time the loop leaves out. Handed over only while the route runs the cut
            // run: an unswitched route keeps its recorded timing until RouteStaySwitch moves it.
            ResolveStayCutPlan(route, mission,
                destination.Found && (originStation || fromGround) ? destination.DockUT : double.NaN);
            // One already on a cut run with other cuts plays those until then too.
            RouteStayCutPlan played = RouteStayCuts.PlayedBy(route.StayCutPlan, route.TransitDuration, route.RunLengthSeconds);
            IReadOnlyList<GhostPlaybackLogic.LoopCut> stayCuts = !route.HasCutRun ? null
                : ReferenceEquals(played, route.StayCutPlan) ? route.StayLoopCuts : ToLoopCuts(played.Cuts);
            mission.DockedStayCuts = stayCuts;
            mission.DockedStayLeadCuts = stayCuts != null ? played.LeadCuts : 0;
            HandOverWaits(route.StayCutPlan, destination.StationPid, mission);
            mission.KnownTrip = KnownTripFor(route, originStation, destination, route.StayCutPlan?.NextStation);

            mission.LoopPlayback = true;
            // A cut run whose cuts are gone (the source changed) plays the recorded run again; it
            // must not repeat faster than that until the switch sets the interval back.
            mission.LoopIntervalSeconds = route.HasCutRun && stayCuts == null
                ? RouteCadence.DeriveDispatchInterval(route.CadenceMultiplier, route.TransitDuration)
                : route.DispatchInterval;
            mission.LoopTimeUnit = LoopTimeUnit.Sec;
            mission.LoopAnchorUT = route.LoopAnchorUT;
            // A stored launch chain is today's timing already.
            mission.LoopTrueWindowsFromUT = route.CountsLaunchChain ? double.NaN : route.TrueWindowsFromUT;
            mission.EarlierCadenceSeconds = route.BackingCadenceSeconds;
            mission.EarlierPhaseAnchorUT = route.BackingPhaseAnchorUT;
            mission.RouteShipsFromUT = route.ShipsFromUT;
            mission.RouteStopsApartSeconds = StopsApartSeconds(route);

            // Rate-limited (per route): BuildMission is called UNCONDITIONALLY every
            // render frame by the ghost-driving selector (and every delivery-clock tick /
            // Logistics-window frame), so a plain Verbose here floods the log (~21k lines
            // in one playtest). The output is static per route, so a per-route, 5s
            // real-time key is enough to keep one build observable without the storm.
            ParsekLog.VerboseRateLimited(Tag, "build-mission-" + missionId,
                $"BuildMission: id={missionId} tree={route.BackingMissionTreeId ?? "<null>"} " +
                $"excludedKeys={copied.ToString(ic)} " +
                $"autoExcludedKeys={autoExcludedCount.ToString(ic)} " +
                $"stationLegKeys={stationLegKeys.ToString(ic)} hiddenPartRecordings={hiddenPartRecordings.ToString(ic)} " +
                $"originStation={(originStation ? route.Origin.VesselPersistentId.ToString(ic) : "none")} " +
                $"destinationStation={(destination.Found ? destination.StationPid.ToString(ic) : "none")} " +
                (destination.Found
                    ? $"destinationStop={destination.StopIndex.ToString(ic)} dockUT={destination.DockUT.ToString("R", ic)} " +
                      $"returnDockUT={mission.KnownTrip.ReturnDockUT.ToString("R", ic)} "
                    : "") +
                $"loopInterval={mission.LoopIntervalSeconds.ToString("R", ic)} " +
                $"stayCuts={(stayCuts?.Count ?? 0).ToString(ic)} " +
                $"loopAnchorUT={route.LoopAnchorUT.ToString("R", ic)} " +
                $"currentUT={currentUT.ToString("R", ic)} (render phase owned by loop clock, anchor floored to spanEnd)",
                5.0);
            return mission;
        }

        /// <summary>
        /// Copies the route's station ladder chain base into its backing mission
        /// (<see cref="RouteLadderChain.ResolveForBuild"/>), the build's clock, and the announced
        /// next launch when the route's own base is used or the route waits for its first launch
        /// and has none (a derived base has no announcement of its own). A
        /// stored base later than <paramref name="currentUT"/> is dropped with one rate-limited
        /// Warn; the derived rule applies then.
        /// </summary>
        internal static void CopyLadderChain(Route route, Mission mission, double currentUT)
        {
            if (route == null || mission == null)
                return;
            var ic = CultureInfo.InvariantCulture;
            StationLadderBase b = RouteLadderChain.ResolveForBuild(
                route, currentUT, out RouteLadderChain.BaseSource source, out bool dropped);
            if (dropped)
                ParsekLog.WarnRateLimited(Tag, "ladder-base-future-" + route.Id,
                    $"Route ladder base: route {RouteIds.Short(route.Id)} stored base " +
                    RouteLadderChain.Format(route.LadderBaseCycle, route.LadderBaseRung, route.LadderBaseLaps, route.LadderBaseUT) +
                    $" is later than ut={currentUT.ToString("R", ic)}; dropped, the build derives one from the cursors",
                    30.0);
            mission.RouteCarriesLaunchChain = true;
            mission.RouteLadderBase = b;
            mission.RouteLadderBaseDeferred = source == RouteLadderChain.BaseSource.Deferred;
            mission.RouteLadderBuildUT = RouteLadderChain.IsUsableUT(currentUT) ? currentUT : double.NaN;
            mission.RouteLadderNextSet = false;
            mission.RouteLadderNext = default;
            if ((source == RouteLadderChain.BaseSource.Route || (source == RouteLadderChain.BaseSource.None && !dropped))
                && route.HasLadderNext)
            {
                mission.RouteLadderNextSet = true;
                mission.RouteLadderNext = new StationCommittedLaunch
                {
                    LaunchUT = route.LadderNextUT,
                    ShiftRevs = route.LadderNextLaps,
                    Cycle = route.LadderNextCycle,
                    Rung = route.LadderNextRung,
                    GridOriginUT = double.NaN,
                    GridOriginKnown = false,
                    CoastLapSeconds = route.LadderNextCoastLapSeconds,
                    Later = route.LadderNextWaits,
                    Circling = route.LadderNextCircling,
                };
            }
            if (source != RouteLadderChain.BaseSource.Route && source != RouteLadderChain.BaseSource.None)
                ParsekLog.VerboseRateLimited(Tag, "ladder-base-derived-" + route.Id + "|" + source + "|" + (b.Set ? b.Cycle.ToString(ic) : "-"),
                    $"Route ladder base: route {RouteIds.Short(route.Id)} derived source={source} " +
                    $"base=[{b}] consumed={RouteLadderChain.ConsumedCursor(route).ToString(ic)} " +
                    $"stamped={(route.HasBackingClock ? "yes" : "no")} at ut={currentUT.ToString("R", ic)}",
                    5.0);
        }

        /// <summary>The station a supply route is locked to (<see cref="ResolveDestinationStation"/>).</summary>
        internal struct RouteDestinationStation
        {
            public bool Found;
            /// <summary>The index in <see cref="Route.Stops"/> of the destination stop.</summary>
            public int StopIndex;
            public uint StationPid;
            public string StationGuid;
            /// <summary>The recorded dock with the station that is the route's meeting: the stop's
            /// own dock UT, else the route-level dock UT of a single-stop route.</summary>
            public double DockUT;
        }

        /// <summary>
        /// The stop a supply route is timed to (todo ROUTES-FINISH-1-0-6 C3), or -1. The ONE place
        /// the choice lives (lock plan section 3, R-4, on the open Q1's recommended answer: each
        /// leg of a route with several stations is timed on its own, so the launch is timed by the
        /// first leg): the FIRST orbital stop (a vessel, not on the surface, pid set) that is not
        /// the start station, so a run A-B-C is timed to B and a round trip A-B-A to B. A surface
        /// stop is skipped (a station after it is still the destination). The stops are the built
        /// route's, so a trimmed route's are its kept stops. If Q1 is ruled otherwise, this one
        /// function changes. Pure apart from the link rows <see cref="VesselLaunchIdentity"/> reads.
        /// </summary>
        internal static int ChooseDestinationStopIndex(Route route)
        {
            if (route?.Stops == null)
                return -1;
            for (int i = 0; i < route.Stops.Count; i++)
            {
                RouteStop stop = route.Stops[i];
                if (stop == null)
                    continue;
                if (stop.Endpoint.IsSurface || stop.Endpoint.VesselPersistentId == 0)
                    continue; // not a station
                if (IsStartStation(route, stop.Endpoint))
                    continue; // a return to the start station is not the destination
                return i;
            }
            return -1;
        }

        /// <summary>
        /// The station a supply route is locked to: the stop
        /// <see cref="ChooseDestinationStopIndex"/> names, when a finite recorded dock UT names the
        /// meeting (the stop's <see cref="RouteStop.RecordedDockUT"/>, the visit's first dock, else
        /// <see cref="Route.RecordedDockUT"/> for a single-stop route). Not found (today's rule
        /// for the backing mission) for a route with no orbital stop other than the start station,
        /// or whose chosen stop has no dock UT (the walk does not fall through to a later stop). Pure apart from the link rows <see cref="VesselLaunchIdentity"/> reads.
        /// </summary>
        internal static RouteDestinationStation ResolveDestinationStation(Route route)
        {
            var none = new RouteDestinationStation { StopIndex = -1, DockUT = double.NaN };
            int index = ChooseDestinationStopIndex(route);
            if (index < 0)
                return none;
            RouteStop stop = route.Stops[index];
            if (stop.Endpoint.IsSurface || stop.Endpoint.VesselPersistentId == 0)
                return none;
            double dockUT = IsFiniteDockUT(stop.RecordedDockUT)
                ? stop.RecordedDockUT
                : route.Stops.Count == 1 && IsFiniteDockUT(route.RecordedDockUT)
                    ? route.RecordedDockUT
                    : double.NaN;
            if (double.IsNaN(dockUT))
                return none;
            return new RouteDestinationStation
            {
                Found = true,
                StopIndex = index,
                StationPid = stop.Endpoint.VesselPersistentId,
                StationGuid = stop.Endpoint.LaunchGuid,
                DockUT = dockUT,
            };
        }

        /// <summary>
        /// The trip as <paramref name="route"/> knows it from its cargo: its start station when that
        /// is in orbit (<see cref="HasOrbitalOriginStation"/>), the stops from the destination on, and
        /// the station the run flies on to (<paramref name="next"/>, null for none), which need not be
        /// one of the route's stops. Null when the route meets no orbital station. The loop-unit
        /// build falls back to it (<see cref="TripTiming.Deciding"/>). Pure apart from the link rows
        /// <see cref="VesselLaunchIdentity"/> reads.
        /// </summary>
        internal static MissionTrip KnownTripFor(
            Route route, bool originStation, in RouteDestinationStation destination, RouteDockedNext next)
        {
            if (!originStation && !destination.Found)
                return null;
            var trip = new MissionTrip();
            if (originStation)
            {
                trip.Start = MissionTripStart.Station;
                trip.StartStationPid = route.Origin.VesselPersistentId;
                trip.StartStationGuid = route.Origin.LaunchGuid;
                trip.StartStation = new MissionTripStation(trip.StartStationPid, trip.StartStationGuid);
                trip.StartUndockUT = route.RecordedOriginUndockUT;
            }
            if (!destination.Found)
                return trip;
            trip.AddStop(destination.StationPid, destination.StationGuid, destination.DockUT, onGround: false);
            for (int i = destination.StopIndex + 1; i < route.Stops.Count; i++)
            {
                RouteStop stop = route.Stops[i];
                if (stop == null || stop.Endpoint.VesselPersistentId == 0 || !IsFiniteDockUT(stop.RecordedDockUT)
                    || (next != null && Math.Abs(stop.RecordedDockUT - next.DockUT) <= StopDockMatchToleranceSeconds))
                    continue;
                trip.AddStop(stop.Endpoint.VesselPersistentId, stop.Endpoint.LaunchGuid, stop.RecordedDockUT,
                    stop.Endpoint.IsSurface);
            }
            if (next != null)
                trip.AddStop(next.StationPid, next.StationGuid, next.DockUT, onGround: false); // the run's last dock
            return trip;
        }

        private static bool IsFiniteDockUT(double ut)
        {
            return ut >= 0.0 && !double.IsNaN(ut) && !double.IsInfinity(ut);
        }

        // The route's start station: a vessel origin (not the Space Center, not a harvest, not on
        // the surface, pid set) that names the same vessel as the endpoint (the stop rule: the same
        // pid with a guid that does not conclusively differ, links allowed, or the same identity by
        // guid).
        private static bool IsStartStation(Route route, RouteEndpoint endpoint)
        {
            if (route.IsKscOrigin || route.IsHarvestOrigin || route.Origin.IsSurface
                || route.Origin.VesselPersistentId == 0 || endpoint.VesselPersistentId == 0)
                return false;
            if (endpoint.VesselPersistentId == route.Origin.VesselPersistentId
                && !VesselLaunchIdentity.GuidsConclusivelyDifferAllowingLinks(route.Origin.LaunchGuid, endpoint.LaunchGuid))
                return true;
            return VesselLaunchIdentity.GuidsPositivelySameIdentity(route.Origin.LaunchGuid, endpoint.LaunchGuid);
        }

        /// <summary>
        /// True when <paramref name="route"/> starts docked at an orbital station: a vessel origin
        /// (not the Space Center, not a harvest), not on the surface, with a known pid and a
        /// recorded origin undock (a Stop start or a mid-tree docked origin, the routes whose loop
        /// starts at that undock). Such a route holds while that station is off the orbit it was
        /// on at the undock (the origin station hold). Pure.
        /// </summary>
        internal static bool HasOrbitalOriginStation(Route route)
        {
            return route != null
                && !route.IsKscOrigin
                && !route.IsHarvestOrigin
                && !route.Origin.IsSurface
                && route.Origin.VesselPersistentId != 0
                && route.RecordedOriginUndockUT > 0.0
                && !double.IsInfinity(route.RecordedOriginUndockUT);
        }

        /// <summary>
        /// (M-MIS-9) Resolves the route's auto-excluded new-interval-key set,
        /// re-deriving only when the backing tree's topology signature changed
        /// (a post-creation branch always moves a count or an id hash) and
        /// caching the result on the route. Unchanged signature returns the
        /// cached set with NO derivation and NO log, so routes whose tree has
        /// not gained branches are byte-identical in behavior. Logs Info once
        /// whenever a re-derivation produces a DIFFERENT set than the cached
        /// one (growth or shrink-to-empty alike); the first derivation of a
        /// session logs only when it actually excludes something.
        /// </summary>
        private static HashSet<string> ResolveAutoExcludedNewIntervalKeys(Route route)
        {
            if (string.IsNullOrEmpty(route.BackingMissionTreeId))
                return route.AutoExcludedNewIntervalKeys; // no backing tree to derive against

            RecordingTree tree = RouteTreeGuard.FindCommittedTree(route.BackingMissionTreeId);
            string signature = ComputeTopologySignature(tree);
            if (string.Equals(signature, route.AutoExcludeTopologySignature, StringComparison.Ordinal))
                return route.AutoExcludedNewIntervalKeys;

            HashSet<string> derived = ComputeAutoExcludedNewIntervalKeys(tree, route);
            // A null previous cache is the session's first derivation (cache
            // warm), not a change: only a non-empty result is news then.
            bool setChanged = route.AutoExcludedNewIntervalKeys == null
                ? derived.Count > 0
                : !route.AutoExcludedNewIntervalKeys.SetEquals(derived);
            route.AutoExcludedNewIntervalKeys = derived;
            route.AutoExcludeTopologySignature = signature;

            if (setChanged)
            {
                ParsekLog.Info(Tag,
                    $"BuildMission: route={route.Id ?? "<no-id>"} auto-excluded set changed to " +
                    $"{derived.Count.ToString(CultureInfo.InvariantCulture)} new interval key(s) " +
                    $"for tree {route.BackingMissionTreeId}; the tree changed after route creation " +
                    "(backing selection frozen to creation-time members)");
            }
            return derived;
        }

        /// <summary>UT tolerance matching a stop's recorded dock UT to the tree's dock branch point.</summary>
        internal const double StopDockMatchToleranceSeconds = 1.0;

        /// <summary>
        /// Derives the <see cref="RouteIntermediateStopRender"/> of a route over its backing
        /// tree. Pure. The middle docks are every stop but the last, plus
        /// <paramref name="droppedStopDockUTs"/>, so a one-stop route has them only through
        /// that list. For each middle dock: the Dock / Board branch point at its
        /// recorded dock UT starts the docked stretch, followed through chain segments to
        /// the Undock branch point that ends it. The undock child that is not on the
        /// transporter's line (the recordings leading to the LAST stop's dock) is the
        /// station's leg: it and everything descending from it are excluded. Where the
        /// station's line carries the transport again before the last dock (it docked back
        /// into the station, whose identity the merged stack keeps), no key can cut it: a
        /// vessel's keys give it one unbroken window, which must reach the second docked stretch.
        /// Those legs go into <see cref="RouteIntermediateStopRender.HiddenLegRecordingIds"/>
        /// instead, and the loop holds every other recording of that line. So does the leg of a
        /// depot the flight starts docked at (<paramref name="originDepot"/>) up to a re-dock
        /// with it. A leg is not excluded when that
        /// would end the loop before the last dock (<paramref name="routeExcludedKeys"/> are
        /// the keys the route excludes anyway). The docked
        /// stretch's recordings hide the station parts named by the dock's route connection
        /// window (its endpoint part set, less any transport part). A dock whose shape does
        /// not resolve is left as recorded and logged.
        /// <paramref name="droppedStopDockUTs"/> are the docks inside the loop that are not
        /// stops: on a trimmed start the stops the provenance clamp dropped
        /// (<see cref="CollectDroppedStopDockUTs"/>), on an untrimmed route a later dock of a
        /// stop and a dock that moved nothing (<see cref="CollectVisitRedockUTs"/>). The
        /// transport still docks there in the recording. Null or empty adds nothing.
        /// </summary>
        internal static RouteIntermediateStopRender ComputeIntermediateStopRender(
            RecordingTree tree, IList<RouteStop> stops, string routeIdForLog = null,
            IList<double> droppedStopDockUTs = null, ICollection<string> routeExcludedKeys = null,
            RouteEndpoint? originDepot = null)
        {
            var result = new RouteIntermediateStopRender();
            int droppedCount = droppedStopDockUTs?.Count ?? 0;
            if (tree?.Recordings == null || tree.BranchPoints == null || stops == null || stops.Count == 0
                || (stops.Count < 2 && droppedCount == 0))
                return result;
            var ic = CultureInfo.InvariantCulture;
            string rid = routeIdForLog ?? "<no-id>";
            // Docks, undocks and legs are read from the flight that counts: a Re-Fly's recording is in
            // no child list of the whole tree. The interval keys below come from the whole tree, as saved.
            RecordingTree wholeTree = tree;
            IReadOnlyList<RecordingSupersedeRelation> supersedes = EffectiveState.CurrentSupersedesOrEmpty();
            if (supersedes.Count > 0)
                tree = MissionCountingFlight.Of(tree, MissionStructureBuilder.Build(tree), supersedes).Tree;

            RouteStop last = stops[stops.Count - 1];
            BranchPoint lastDock = last != null ? FindDockBranchPoint(tree, last.RecordedDockUT) : null;
            if (lastDock == null)
            {
                ParsekLog.Verbose(Tag,
                    $"IntermediateStopRender: route={rid} tree={tree.Id ?? "<null>"} no dock branch point at the last stop " +
                    $"(dockUT={(last != null ? last.RecordedDockUT.ToString("R", ic) : "<null>")}) -> nothing trimmed");
                return result;
            }
            // At a two-parent dock (the transport docking back into a vessel of the tree, a
            // re-dock at a stop included) only the transport's parent is on its line, so the
            // station's leg between the undock and the re-dock is found as the station's.
            HashSet<string> transporterLine = ResolveTransporterLine(tree, last.RecordedDockUT, out int unresolvedMerges)
                ?? new HashSet<string>(StringComparer.Ordinal);

            int resolved = 0;
            int unresolved = 0;
            // Per middle stop with a station leg: the undock UT and that stop's station legs.
            var stationLegsByUndock = new List<KeyValuePair<double, HashSet<string>>>();
            for (int i = 0; i < stops.Count - 1; i++)
            {
                RouteStop stop = stops[i];
                if (stop == null || stop.RecordedDockUT < 0)
                {
                    unresolved++;
                    continue;
                }
                RenderMiddleStop(tree, stop.RecordedDockUT, "stop=" + i.ToString(ic), rid, transporterLine,
                    result, stationLegsByUndock, ref resolved, ref unresolved);
            }
            for (int j = 0; j < droppedCount; j++)
            {
                RenderMiddleStop(tree, droppedStopDockUTs[j], "droppedStop=" + j.ToString(ic), rid, transporterLine,
                    result, stationLegsByUndock, ref resolved, ref unresolved);
            }

            List<KeyValuePair<double, HashSet<string>>> originLegsByUndock = CollectOriginDepotLegs(
                tree, transporterLine, originDepot, last.RecordedDockUT);
            if (stationLegsByUndock.Count > 0 || originLegsByUndock.Count > 0)
            {
                MissionStructure structure = MissionStructureBuilder.Build(wholeTree);
                List<MissionCompositionNode> roots = MissionCompositionBuilder.Build(structure);
                CutStationLegs(tree, structure, roots, stationLegsByUndock,
                    transporterLine, last.RecordedDockUT, routeExcludedKeys, result.ExcludedIntervalKeys,
                    $"IntermediateStopRender: route={rid}", result.HiddenLegRecordingIds);
                // Hidden only, never cut by key: a saved route's loop must not shorten.
                MissionThroughLineView view = originLegsByUndock.Count > 0
                    ? MissionThroughLineBuilder.Build(structure)
                    : null;
                for (int k = 0; view != null && roots != null && k < originLegsByUndock.Count; k++)
                    RemoveLinesCarryingTransport(tree, roots,
                        LineHeadsHoldingLegs(view, originLegsByUndock[k].Value), transporterLine,
                        originLegsByUndock[k].Key - BoundaryEpsilonSeconds, last.RecordedDockUT,
                        originLegsByUndock[k].Value, result.HiddenLegRecordingIds);
            }

            ParsekLog.Verbose(Tag,
                $"IntermediateStopRender: route={rid} tree={tree.Id ?? "<null>"} middleStops={(stops.Count - 1).ToString(ic)} " +
                (droppedCount > 0 ? $"droppedStops={droppedCount.ToString(ic)} " : "") +
                $"resolved={resolved.ToString(ic)} unresolved={unresolved.ToString(ic)} " +
                $"stationLegRecordings={result.StationLegRecordingIds.Count.ToString(ic)} " +
                $"excludedKeys={result.ExcludedIntervalKeys.Count.ToString(ic)} " +
                $"hiddenPartRecordings={result.HiddenPartPidsByRecordingId.Count.ToString(ic)} " +
                $"unresolvedMerges={unresolvedMerges.ToString(ic)} " +
                $"hiddenStationLegs={result.HiddenLegRecordingIds.Count.ToString(ic)}" +
                (result.HiddenLegRecordingIds.Count > 0
                    ? $" [{string.Join(",", SortedOrdinal(result.HiddenLegRecordingIds))}]"
                    : ""));
            return result;
        }

        // Per undock before the last dock at which the transport left the depot the flight starts
        // docked at (the child off its line is that vessel): the undock UT and the depot's legs.
        // Empty without such a depot. The depot is not a stop, so RenderMiddleStop never reads the
        // undock the flight starts with.
        private static List<KeyValuePair<double, HashSet<string>>> CollectOriginDepotLegs(
            RecordingTree tree, HashSet<string> transporterLine, RouteEndpoint? originDepot, double lastDockUT)
        {
            var legsByUndock = new List<KeyValuePair<double, HashSet<string>>>();
            if (!originDepot.HasValue || originDepot.Value.VesselPersistentId == 0)
                return legsByUndock;
            for (int i = 0; i < tree.BranchPoints.Count; i++)
            {
                BranchPoint bp = tree.BranchPoints[i];
                if (bp == null || bp.Type != BranchPointType.Undock || bp.ChildRecordingIds == null
                    || !(bp.UT < lastDockUT - BoundaryEpsilonSeconds)
                    || CountOnLine(bp.ChildRecordingIds, transporterLine) != 1)
                    continue;
                var legs = new HashSet<string>(StringComparer.Ordinal);
                for (int c = 0; c < bp.ChildRecordingIds.Count; c++)
                {
                    Recording child = FindRecording(tree, bp.ChildRecordingIds[c]);
                    if (child != null && !transporterLine.Contains(child.RecordingId)
                        && child.VesselPersistentId == originDepot.Value.VesselPersistentId
                        && !VesselLaunchIdentity.GuidsConclusivelyDifferAllowingLinks(
                            originDepot.Value.LaunchGuid, child.RecordedVesselGuid))
                        CollectOffshootDescendants(tree, child.RecordingId, transporterLine, legs);
                }
                if (legs.Count > 0)
                    legsByUndock.Add(new KeyValuePair<double, HashSet<string>>(bp.UT, legs));
            }
            return legsByUndock;
        }

        /// <summary>
        /// Adds to <paramref name="into"/> the interval keys of the station legs a transport left
        /// behind at the undocks of <paramref name="legsByUndock"/> (undock UT, that undock's
        /// station-side recordings).
        /// The station leg is not always its own through-line: when the docked recording
        /// carries the STATION's identity (KSP keeps the dominant vessel's), the station's
        /// leg after the undock continues that line as a "/segN" interval whose key names
        /// the docked recording. So the keys are found by line, not by key name: every
        /// selectable interval of a through-line holding one of the undock's station legs
        /// that starts at or after that undock. The transporter's continuation is
        /// the undock's other child, so it is never on such a line.
        /// A line that carries the transport again before <paramref name="lastDockUT"/> is not cut:
        /// its station legs up to there go into <paramref name="hiddenLegs"/> (null: not asked).
        /// A cut that would end the loop before that dock is not made either. Both are logged.
        /// </summary>
        private static void CutStationLegs(
            RecordingTree tree, MissionStructure structure, List<MissionCompositionNode> roots,
            List<KeyValuePair<double, HashSet<string>>> legsByUndock, HashSet<string> transporterLine,
            double lastDockUT, ICollection<string> routeExcludedKeys, HashSet<string> into, string logPrefix,
            HashSet<string> hiddenLegs = null)
        {
            var ic = CultureInfo.InvariantCulture;
            MissionThroughLineView view = MissionThroughLineBuilder.Build(structure);
            if (roots == null || view == null)
                return;
            for (int k = 0; k < legsByUndock.Count; k++)
            {
                HashSet<string> stationHeads = LineHeadsHoldingLegs(view, legsByUndock[k].Value);
                double undockUT = legsByUndock[k].Key;
                double fromUT = undockUT - BoundaryEpsilonSeconds;
                // Keys give a vessel one unbroken window, so a line that carries the
                // transport again after this undock (it docked back into the station and
                // the merged stack is on the station's line) cannot be cut here at all.
                int linesKept = RemoveLinesCarryingTransport(
                    tree, roots, stationHeads, transporterLine, fromUT, lastDockUT,
                    legsByUndock[k].Value, hiddenLegs);
                if (linesKept > 0)
                    ParsekLog.Verbose(Tag,
                        $"{logPrefix} station line carries the transport again after " +
                        $"the undock at {undockUT.ToString("R", ic)} -> not cut there, lines={linesKept.ToString(ic)}");
                var keys = new HashSet<string>(StringComparer.Ordinal);
                for (int r = 0; r < roots.Count; r++)
                    CollectStationLineKeys(roots[r], stationHeads, fromUT, keys);
                keys.ExceptWith(into);
                if (keys.Count == 0)
                    continue;
                if (CutTakesDockOutOfLoop(tree, view, roots, into, keys, routeExcludedKeys, lastDockUT))
                {
                    ParsekLog.Verbose(Tag,
                        $"{logPrefix} cutting the station's leg after the undock at " +
                        $"{undockUT.ToString("R", ic)} would take the last dock out of the loop " +
                        $"(dockUT={lastDockUT.ToString("R", ic)}) -> not cut");
                    continue;
                }
                into.UnionWith(keys);
            }
        }

        // The heads of the through-lines that hold one of legIds.
        private static HashSet<string> LineHeadsHoldingLegs(MissionThroughLineView view, HashSet<string> legIds)
        {
            var heads = new HashSet<string>(StringComparer.Ordinal);
            foreach (var line in view.ByHeadId)
            {
                List<string> members = line.Value?.MemberLegIds;
                if (members == null)
                    continue;
                for (int m = 0; m < members.Count; m++)
                {
                    if (members[m] != null && legIds.Contains(members[m]))
                    {
                        heads.Add(line.Key);
                        break;
                    }
                }
            }
            return heads;
        }

        /// <summary>
        /// The legs of the depots an untrimmed route from a depot leaves behind before its last
        /// dock (the depot it starts at included): the live depot is there, so a drawn copy is
        /// wrong, and a leg recorded past the last dock would run the loop on to its end. Read
        /// from every Undock branch point before <paramref name="lastDockUT"/>: the children off
        /// the transporter's line (<see cref="ResolveTransporterLine"/>), cut by
        /// <see cref="CutStationLegs"/>. An undock with no child on that line, or more than one,
        /// cannot be told apart and is left; so is everything when the tree has no Dock branch
        /// point at the last dock. <paramref name="routeExcludedKeys"/> are the keys the route
        /// excludes already; only keys beyond them are returned. For new builds only: the
        /// auto-exclude of a saved route does not re-derive it, so no saved loop shortens. Pure.
        /// </summary>
        internal static HashSet<string> ComputeDepotLegExcludedIntervalKeys(
            RecordingTree tree, double lastDockUT, ICollection<string> routeExcludedKeys)
        {
            var keys = new HashSet<string>();
            HashSet<string> transporterLine = ResolveTransporterLine(tree, lastDockUT, out int unresolvedMerges);
            if (transporterLine == null)
                return keys;
            var legsByUndock = new List<KeyValuePair<double, HashSet<string>>>();
            int unresolved = 0;
            for (int i = 0; i < tree.BranchPoints.Count; i++)
            {
                BranchPoint bp = tree.BranchPoints[i];
                if (bp == null || bp.Type != BranchPointType.Undock || bp.ChildRecordingIds == null
                    || !(bp.UT < lastDockUT - BoundaryEpsilonSeconds))
                    continue;
                if (CountOnLine(bp.ChildRecordingIds, transporterLine) != 1)
                {
                    unresolved++;
                    continue;
                }
                var legs = new HashSet<string>(StringComparer.Ordinal);
                for (int c = 0; c < bp.ChildRecordingIds.Count; c++)
                {
                    string childId = bp.ChildRecordingIds[c];
                    if (!string.IsNullOrEmpty(childId) && !transporterLine.Contains(childId))
                        CollectOffshootDescendants(tree, childId, transporterLine, legs);
                }
                if (legs.Count > 0)
                    legsByUndock.Add(new KeyValuePair<double, HashSet<string>>(bp.UT, legs));
            }
            if (legsByUndock.Count > 0)
            {
                MissionStructure structure = MissionStructureBuilder.Build(tree);
                CutStationLegs(tree, structure, MissionCompositionBuilder.Build(structure), legsByUndock,
                    transporterLine, lastDockUT, routeExcludedKeys, keys,
                    $"ComputeDepotLegExcludedIntervalKeys: tree={tree.Id ?? "<null>"}");
                if (routeExcludedKeys != null)
                    keys.ExceptWith(routeExcludedKeys);
            }
            var ic = CultureInfo.InvariantCulture;
            ParsekLog.Verbose(Tag,
                $"ComputeDepotLegExcludedIntervalKeys: tree={tree.Id ?? "<null>"} lastDockUT={lastDockUT.ToString("R", ic)} " +
                $"undocks={legsByUndock.Count.ToString(ic)} unresolvedUndocks={unresolved.ToString(ic)} " +
                $"unresolvedMerges={unresolvedMerges.ToString(ic)} added={keys.Count.ToString(ic)}");
            return keys;
        }

        // Drops from lineHeads every line whose run holds a recording of the transporter that
        // starts at or after fromUT and before the last dock, and returns how many were dropped.
        // The legs of legIds that lie on a dropped line before its last such recording go into
        // hiddenLegs (null: not asked): the line is drawn after them, so leaving them out of the
        // loop never moves its end.
        private static int RemoveLinesCarryingTransport(
            RecordingTree tree, List<MissionCompositionNode> roots, HashSet<string> lineHeads,
            HashSet<string> transporterLine, double fromUT, double lastDockUT,
            HashSet<string> legIds, HashSet<string> hiddenLegs)
        {
            var carrying = new HashSet<string>(StringComparer.Ordinal);
            var pending = new Stack<MissionCompositionNode>(roots);
            while (pending.Count > 0)
            {
                MissionCompositionNode node = pending.Pop();
                if (node == null)
                    continue;
                for (int i = 0; i < node.Children.Count; i++)
                    pending.Push(node.Children[i]);
                if (node.RunLegIds == null || string.IsNullOrEmpty(node.OwnerHeadId)
                    || !lineHeads.Contains(node.OwnerHeadId) || carrying.Contains(node.OwnerHeadId))
                    continue;
                for (int i = node.RunLegIds.Count - 1; i >= 0; i--)
                {
                    string id = node.RunLegIds[i];
                    if (carrying.Contains(node.OwnerHeadId))
                    {
                        if (id != null && legIds.Contains(id))
                            hiddenLegs.Add(id);
                        continue;
                    }
                    Recording rec = transporterLine.Contains(id ?? "") ? FindRecording(tree, id) : null;
                    if (rec != null && rec.StartUT >= fromUT && rec.StartUT < lastDockUT - BoundaryEpsilonSeconds)
                    {
                        carrying.Add(node.OwnerHeadId);
                        if (hiddenLegs == null)
                            break;
                    }
                }
            }
            lineHeads.ExceptWith(carrying);
            return carrying.Count;
        }

        // True when the route's loop reaches the last dock without newKeys and ends before it
        // with them: a route whose loop does not hold its last dock never delivers there.
        private static bool CutTakesDockOutOfLoop(
            RecordingTree tree, MissionThroughLineView view, List<MissionCompositionNode> roots,
            HashSet<string> keysSoFar, HashSet<string> newKeys, ICollection<string> routeExcludedKeys,
            double lastDockUT)
        {
            var recordings = new List<Recording>(tree.Recordings.Values);
            var excluded = new HashSet<string>(keysSoFar, StringComparer.Ordinal);
            if (routeExcludedKeys != null)
                excluded.UnionWith(routeExcludedKeys);
            if (LoopSpanEndUT(view, roots, recordings, excluded) < lastDockUT)
                return false;
            excluded.UnionWith(newKeys);
            return LoopSpanEndUT(view, roots, recordings, excluded) < lastDockUT;
        }

        // The recordings a route's loop may take a member from: the unit builder leaves out what a
        // merged Re-Fly replaced, so a span read here has to as well.
        private static Dictionary<string, int> CountingIndexOf(List<Recording> recordings)
            => MissionCountingFlight.BuildIndexById(recordings, EffectiveState.CurrentSupersedesOrEmpty());

        // The loop unit's span end for a set of excluded keys, by the unit builder's own rule.
        private static double LoopSpanEndUT(
            MissionThroughLineView view, List<MissionCompositionNode> roots, List<Recording> recordings,
            HashSet<string> excludedKeys)
        {
            Dictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow> windows =
                MissionMemberWindows.ComputeTrimmedMemberWindows(
                    view, roots, recordings, excludedKeys, CountingIndexOf(recordings), out _, out _);
            return windows.Count == 0
                ? double.NegativeInfinity
                : MissionMemberWindows.ComputeTimingSpanEndUT(windows, recordings, out _);
        }

        // One middle dock of ComputeIntermediateStopRender (a kept middle stop or a dropped
        // stop): masks the docked stretch's station parts and collects the station's leg
        // after the undock. stopLabel names the stop on its log line ("stop=N" or
        // "droppedStop=N").
        private static void RenderMiddleStop(
            RecordingTree tree, double dockUT, string stopLabel, string rid, HashSet<string> transporterLine,
            RouteIntermediateStopRender result, List<KeyValuePair<double, HashSet<string>>> stationLegsByUndock,
            ref int resolved, ref int unresolved)
        {
            var ic = CultureInfo.InvariantCulture;
            BranchPoint dock = FindDockBranchPoint(tree, dockUT);
            if (dock == null || dock.ChildRecordingIds == null || dock.ChildRecordingIds.Count == 0)
            {
                unresolved++;
                ParsekLog.Verbose(Tag,
                    $"IntermediateStopRender: route={rid} {stopLabel} no dock branch point at " +
                    $"dockUT={dockUT.ToString("R", ic)} -> stop drawn as recorded");
                return;
            }

            // The docked stretch: the dock child, then its chain successors, up to the undock.
            var docked = new List<Recording>();
            BranchPoint undock = null;
            Recording cur = FindRecording(tree, dock.ChildRecordingIds[0]);
            int guard = 0;
            while (cur != null && guard++ < 64)
            {
                docked.Add(cur);
                BranchPoint next = FindChildBranchPoint(tree, cur);
                if (next != null)
                {
                    if (next.Type == BranchPointType.Undock)
                        undock = next;
                    break;
                }
                cur = FindChainSuccessor(tree, cur);
            }
            List<Recording> splitStay = RouteSplitStay.FindSplitStayLegs(tree, docked, dockUT, out BranchPoint lastUndock);
            if (splitStay != null)
            {
                docked = splitStay;
                undock = lastUndock;
            }

            // Station parts the docked stretch hides.
            HashSet<uint> stationParts = FindStationPartPids(
                docked, dockUT, RouteAnalysisEngine.CollectFlippedWindowIds(tree));
            if (stationParts != null && stationParts.Count > 0)
            {
                for (int d = 0; d < docked.Count; d++)
                {
                    if (!string.IsNullOrEmpty(docked[d].RecordingId))
                        result.HiddenPartPidsByRecordingId[docked[d].RecordingId] = stationParts;
                }
            }

            // A ship that was docked at the station and left during the stay is made of parts the
            // docked stretch hides, so its own flight is not drawn either.
            int stationLegs = 0;
            for (int d = 0; splitStay != null && stationParts != null && d < docked.Count - 1; d++)
            {
                BranchPoint left = FindChildBranchPoint(tree, docked[d]);
                if (left == null || left.Type != BranchPointType.Undock || left.ChildRecordingIds == null)
                    continue;
                var leavingLegs = new HashSet<string>(StringComparer.Ordinal);
                for (int c = 0; c < left.ChildRecordingIds.Count; c++)
                {
                    string childId = left.ChildRecordingIds[c];
                    if (string.IsNullOrEmpty(childId) || transporterLine.Contains(childId))
                        continue;
                    List<uint> parts = VesselSnapshotOps.CollectPartPersistentIds(
                        FindRecording(tree, childId)?.GhostVisualSnapshot);
                    if (parts == null || parts.Count == 0 || !stationParts.IsSupersetOf(parts))
                        continue;
                    CollectDescendantRecordingIds(tree, childId, leavingLegs, transporterLine);
                    stationLegs++;
                }
                if (leavingLegs.Count > 0)
                {
                    result.StationLegRecordingIds.UnionWith(leavingLegs);
                    stationLegsByUndock.Add(new KeyValuePair<double, HashSet<string>>(left.UT, leavingLegs));
                }
            }

            // The station's leg after the undock.
            if (undock != null && undock.ChildRecordingIds != null)
            {
                bool transporterContinues = false;
                for (int c = 0; c < undock.ChildRecordingIds.Count; c++)
                {
                    if (transporterLine.Contains(undock.ChildRecordingIds[c] ?? ""))
                        transporterContinues = true;
                }
                if (transporterContinues)
                {
                    var stopLegs = new HashSet<string>(StringComparer.Ordinal);
                    for (int c = 0; c < undock.ChildRecordingIds.Count; c++)
                    {
                        string childId = undock.ChildRecordingIds[c];
                        if (string.IsNullOrEmpty(childId) || transporterLine.Contains(childId))
                            continue;
                        CollectDescendantRecordingIds(tree, childId, stopLegs, transporterLine);
                        stationLegs++;
                    }
                    if (stopLegs.Count > 0)
                    {
                        result.StationLegRecordingIds.UnionWith(stopLegs);
                        stationLegsByUndock.Add(new KeyValuePair<double, HashSet<string>>(undock.UT, stopLegs));
                    }
                }
            }
            resolved++;
            ParsekLog.Verbose(Tag,
                $"IntermediateStopRender: route={rid} {stopLabel} dockUT={dockUT.ToString("R", ic)} " +
                $"dockedRecordings={docked.Count.ToString(ic)} hiddenStationParts={(stationParts?.Count ?? 0).ToString(ic)} " +
                $"undock={(undock != null ? undock.UT.ToString("R", ic) : "<none>")} stationLegs={stationLegs.ToString(ic)}");
        }

        /// <summary>
        /// The loop start of a route whose start the player trimmed: the start undock of a
        /// Stop start (<see cref="Route.RecordedOriginUndockUT"/>), T of a mining start
        /// (<see cref="Route.SpanStartFloorUT"/>). NaN for a Default start (an end-only trim
        /// included: it keeps every stop before its end) and for an unset value. Pure.
        /// </summary>
        internal static double TrimmedLoopStartUT(Route route)
        {
            if (route == null)
                return double.NaN;
            double ut;
            if (route.StartKind == RouteStartKind.Stop)
                ut = route.RecordedOriginUndockUT;
            else if (route.StartKind == RouteStartKind.Harvest)
                ut = route.SpanStartFloorUT;
            else
                return double.NaN;
            return ut > 0.0 && !double.IsInfinity(ut) ? ut : double.NaN;
        }

        /// <summary>
        /// The docks of a trimmed route's dropped stops, read from the tree: the dock UT of
        /// every complete route connection window on the transporter's line (the ancestry of
        /// the Dock branch point at the last kept stop; docking-port windows only, a claw grab
        /// is never a dropped stop) that the transport docked after
        /// <paramref name="loopStartUT"/> and before the last kept stop, and that is not a
        /// kept stop's dock. These are the stops the provenance clamp dropped (nothing left
        /// to load or deliver there); the transport still docks there in the recording, so
        /// the route renders them like middle stops. Sorted, one per dock. Empty on any guard
        /// failure. Pure.
        /// </summary>
        internal static List<double> CollectDroppedStopDockUTs(
            RecordingTree tree, IList<RouteStop> stops, double loopStartUT)
        {
            var dockUTs = new List<double>();
            if (tree?.Recordings == null || tree.BranchPoints == null || stops == null || stops.Count == 0
                || double.IsNaN(loopStartUT) || double.IsInfinity(loopStartUT))
                return dockUTs;
            RouteStop last = stops[stops.Count - 1];
            BranchPoint lastDock = last != null ? FindDockBranchPoint(tree, last.RecordedDockUT) : null;
            if (lastDock == null)
                return dockUTs;
            HashSet<string> transporterLine = ResolveTransporterLine(tree, last.RecordedDockUT, out _);
            if (transporterLine == null)
                return dockUTs;
            double before = last.RecordedDockUT - StopDockMatchToleranceSeconds;
            foreach (string id in transporterLine)
            {
                List<RouteConnectionWindow> windows = FindRecording(tree, id)?.RouteConnectionWindows;
                if (windows == null)
                    continue;
                for (int w = 0; w < windows.Count; w++)
                {
                    RouteConnectionWindow win = windows[w];
                    // A claw grab is never read as a dropped stop: an empty grab (an asteroid
                    // capture, a derelict tug) was never a stop at all (the analysis drops it
                    // before the clamp), and its grabbed object stays drawn on the ghost.
                    if (win == null || !win.IsComplete || win.TransferKind == RouteConnectionKind.Grapple)
                        continue;
                    double ut = win.DockUT;
                    if (double.IsNaN(ut) || double.IsInfinity(ut) || !(ut > loopStartUT) || !(ut < before))
                        continue;
                    if (IsNearAny(ut, stops, dockUTs))
                        continue;
                    dockUTs.Add(ut);
                }
            }
            dockUTs.Sort();
            return dockUTs;
        }

        /// <summary>
        /// The docks of an untrimmed route that are not its stops but lie between its loop
        /// start and its last stop on the transporter's line (todo ROUTES-FINISH-1-0-6 A7): the
        /// later docks of a middle stop made of several docks at one vessel, and a dock that
        /// moved nothing, before the first stop (an empty first visit at the destination
        /// included, todo ROUTE-SECOND-VISIT-DESTINATION-STATION-GHOST) or after it. The
        /// transport still docks there in the recording, so each is rendered like a middle stop
        /// (its station parts hidden, the station's leg after its undock not drawn). A route
        /// stored before A7 has every such dock as a stop, so this is empty for it.
        /// <paramref name="loopStartUT"/> is the undock a docked origin leaves at, which keeps
        /// the origin's own docks out; any smaller value than the first dock otherwise. Empty
        /// when the first stop has no dock UT. Pure.
        /// </summary>
        internal static List<double> CollectVisitRedockUTs(
            RecordingTree tree, IList<RouteStop> stops, double loopStartUT)
        {
            if (stops == null || stops.Count == 0)
                return new List<double>();
            double firstDockUT = stops[0]?.RecordedDockUT ?? -1.0;
            if (!(firstDockUT >= 0.0) || double.IsInfinity(firstDockUT))
                return new List<double>();
            List<double> dockUTs = CollectDroppedStopDockUTs(tree, stops, loopStartUT);
            if (dockUTs.Count > 0)
            {
                var ic = CultureInfo.InvariantCulture;
                var sb = new System.Text.StringBuilder();
                for (int i = 0; i < dockUTs.Count; i++)
                    sb.Append(i == 0 ? "" : ",").Append(dockUTs[i].ToString("R", ic));
                ParsekLog.Verbose(Tag,
                    $"IntermediateStopRender: tree={tree?.Id ?? "<null>"} non-stop docks in the loop " +
                    $"count={dockUTs.Count.ToString(ic)} dockUTs=[{sb}] -> rendered like middle stops");
            }
            return dockUTs;
        }

        // The builder leaves a single-stop route's stop without its own dock UT (-1, the
        // codec omits it); the route-level RecordedDockUT is that stop's dock. Returns the
        // stops with the last one's dock UT filled in from it when it is missing, else the
        // stops unchanged.
        private static IList<RouteStop> WithLastDockUT(List<RouteStop> stops, double routeDockUT)
        {
            RouteStop last = stops[stops.Count - 1];
            if ((last != null && last.RecordedDockUT >= 0) || !(routeDockUT >= 0))
                return stops;
            var copy = new List<RouteStop>(stops);
            copy[copy.Count - 1] = new RouteStop { RecordedDockUT = routeDockUT };
            return copy;
        }

        // True when ut is within the dock match tolerance of a kept stop's dock or of a
        // dock already collected.
        private static bool IsNearAny(double ut, IList<RouteStop> stops, List<double> collected)
        {
            for (int i = 0; i < stops.Count; i++)
            {
                if (stops[i] != null && Math.Abs(stops[i].RecordedDockUT - ut) <= StopDockMatchToleranceSeconds)
                    return true;
            }
            for (int i = 0; i < collected.Count; i++)
            {
                if (Math.Abs(collected[i] - ut) <= StopDockMatchToleranceSeconds)
                    return true;
            }
            return false;
        }

        // The Dock / Board branch point nearest dockUT, within the match tolerance.
        private static BranchPoint FindDockBranchPoint(RecordingTree tree, double dockUT)
        {
            if (double.IsNaN(dockUT) || dockUT < 0)
                return null;
            BranchPoint best = null;
            double bestDelta = StopDockMatchToleranceSeconds;
            for (int i = 0; i < tree.BranchPoints.Count; i++)
            {
                BranchPoint bp = tree.BranchPoints[i];
                if (bp == null || (bp.Type != BranchPointType.Dock && bp.Type != BranchPointType.Board))
                    continue;
                double delta = Math.Abs(bp.UT - dockUT);
                if (delta <= bestDelta)
                {
                    bestDelta = delta;
                    best = bp;
                }
            }
            return best;
        }

        private static BranchPoint FindBranchPoint(RecordingTree tree, string id)
        {
            for (int i = 0; i < tree.BranchPoints.Count; i++)
            {
                BranchPoint bp = tree.BranchPoints[i];
                if (bp != null && string.Equals(bp.Id, id, StringComparison.Ordinal))
                    return bp;
            }
            return null;
        }

        // The branch point rec ends at: its ChildBranchPointId, else the branch point that
        // lists it as a parent.
        private static BranchPoint FindChildBranchPoint(RecordingTree tree, Recording rec)
        {
            if (!string.IsNullOrEmpty(rec.ChildBranchPointId))
            {
                BranchPoint byId = FindBranchPoint(tree, rec.ChildBranchPointId);
                if (byId != null)
                    return byId;
            }
            for (int i = 0; i < tree.BranchPoints.Count; i++)
            {
                BranchPoint bp = tree.BranchPoints[i];
                if (bp?.ParentRecordingIds != null && bp.ParentRecordingIds.Contains(rec.RecordingId))
                    return bp;
            }
            return null;
        }

        // The branch point rec starts at: its ParentBranchPointId, else the branch point
        // that lists it as a child.
        private static BranchPoint FindParentBranchPoint(RecordingTree tree, Recording rec)
        {
            if (!string.IsNullOrEmpty(rec.ParentBranchPointId))
            {
                BranchPoint byId = FindBranchPoint(tree, rec.ParentBranchPointId);
                if (byId != null)
                    return byId;
            }
            for (int i = 0; i < tree.BranchPoints.Count; i++)
            {
                BranchPoint bp = tree.BranchPoints[i];
                if (bp?.ChildRecordingIds != null && bp.ChildRecordingIds.Contains(rec.RecordingId))
                    return bp;
            }
            return null;
        }

        private static Recording FindRecording(RecordingTree tree, string id)
        {
            if (string.IsNullOrEmpty(id))
                return null;
            return tree.Recordings.TryGetValue(id, out Recording rec) ? rec : null;
        }

        // The next segment of rec's chain in the same tree (ChainIndex + 1), or null.
        private static Recording FindChainSuccessor(RecordingTree tree, Recording rec)
        {
            if (rec == null || string.IsNullOrEmpty(rec.ChainId) || rec.ChainIndex < 0)
                return null;
            foreach (Recording other in tree.Recordings.Values)
            {
                if (other != null && other.ChainIndex == rec.ChainIndex + 1
                    && string.Equals(other.ChainId, rec.ChainId, StringComparison.Ordinal))
                    return other;
            }
            return null;
        }

        // The previous segment of rec's chain in the same tree (ChainIndex - 1), or null.
        private static Recording FindChainPredecessor(RecordingTree tree, Recording rec)
        {
            if (rec == null || string.IsNullOrEmpty(rec.ChainId) || rec.ChainIndex <= 0)
                return null;
            foreach (Recording other in tree.Recordings.Values)
            {
                if (other != null && other.ChainIndex == rec.ChainIndex - 1
                    && string.Equals(other.ChainId, rec.ChainId, StringComparison.Ordinal))
                    return other;
            }
            return null;
        }

        // rootId and every recording descending from it: chain successors and the children
        // of each recording's child branch point, transitively, never entering a recording
        // on transporterLine (null: no limit).
        private static void CollectDescendantRecordingIds(
            RecordingTree tree, string rootId, HashSet<string> into, HashSet<string> transporterLine)
        {
            var stack = new Stack<string>();
            stack.Push(rootId);
            while (stack.Count > 0)
            {
                string id = stack.Pop();
                // The station's leg ends where it docks back into the transport (a re-dock
                // at the same stop): the merged recording and everything after it are the
                // transporter's.
                if (string.IsNullOrEmpty(id) || (transporterLine != null && transporterLine.Contains(id))
                    || !into.Add(id))
                    continue;
                Recording rec = FindRecording(tree, id);
                if (rec == null)
                    continue;
                Recording next = FindChainSuccessor(tree, rec);
                if (next != null && !string.IsNullOrEmpty(next.RecordingId))
                    stack.Push(next.RecordingId);
                {
                    BranchPoint bp = FindChildBranchPoint(tree, rec);
                    if (bp?.ChildRecordingIds != null)
                    {
                        for (int c = 0; c < bp.ChildRecordingIds.Count; c++)
                            stack.Push(bp.ChildRecordingIds[c]);
                    }
                }
            }
        }

        private static bool IsFlipped(RouteConnectionWindow window, HashSet<string> flippedWindowIds)
        {
            return flippedWindowIds != null && !string.IsNullOrEmpty(window?.WindowId)
                && flippedWindowIds.Contains(window.WindowId);
        }

        // True when the window recorded at this Dock branch point was flown from the station's half.
        private static bool IsFlippedDock(RecordingTree tree, BranchPoint dock, HashSet<string> flippedWindowIds)
        {
            if (flippedWindowIds == null || dock.ChildRecordingIds == null)
                return false;
            for (int c = 0; c < dock.ChildRecordingIds.Count; c++)
            {
                List<RouteConnectionWindow> windows =
                    FindRecording(tree, dock.ChildRecordingIds[c])?.RouteConnectionWindows;
                for (int w = 0; windows != null && w < windows.Count; w++)
                {
                    if (IsFlipped(windows[w], flippedWindowIds)
                        && Math.Abs(windows[w].DockUT - dock.UT) <= StopDockMatchToleranceSeconds)
                        return true;
                }
            }
            return false;
        }

        // The station part pids of the docked stretch: the endpoint part set of the route
        // connection window recorded at this dock, less any transport part (the other way
        // round when the dock was flown from the station's half). Null when no window names
        // the station's parts.
        private static HashSet<uint> FindStationPartPids(
            List<Recording> docked, double dockUT, HashSet<string> flippedWindowIds)
        {
            for (int d = 0; d < docked.Count; d++)
            {
                List<RouteConnectionWindow> windows = docked[d].RouteConnectionWindows;
                if (windows == null)
                    continue;
                for (int w = 0; w < windows.Count; w++)
                {
                    RouteConnectionWindow win = windows[w];
                    if (win == null || win.EndpointPartPersistentIds == null || win.EndpointPartPersistentIds.Count == 0)
                        continue;
                    if (!double.IsNaN(win.DockUT) && Math.Abs(win.DockUT - dockUT) > StopDockMatchToleranceSeconds)
                        continue;
                    bool flipped = IsFlipped(win, flippedWindowIds);
                    List<uint> station = flipped ? win.TransportPartPersistentIds : win.EndpointPartPersistentIds;
                    List<uint> transport = flipped ? win.EndpointPartPersistentIds : win.TransportPartPersistentIds;
                    var pids = new HashSet<uint>(station);
                    if (transport != null)
                        pids.ExceptWith(transport);
                    return pids;
                }
            }
            return null;
        }

        // Adds the key of every selectable interval on one of the given through-lines that
        // starts at or after fromUT.
        private static void CollectStationLineKeys(
            MissionCompositionNode node, HashSet<string> lineHeads, double fromUT, HashSet<string> into)
        {
            if (node == null)
                return;
            if (node.IsSelectable && !string.IsNullOrEmpty(node.HeadLegId)
                && !string.IsNullOrEmpty(node.OwnerHeadId) && lineHeads.Contains(node.OwnerHeadId)
                && node.StartUT >= fromUT)
                into.Add(node.HeadLegId);
            for (int i = 0; i < node.Children.Count; i++)
                CollectStationLineKeys(node.Children[i], lineHeads, fromUT, into);
        }

        // Signature-gated cache of ComputeIntermediateStopRender on the route: the backing
        // tree's topology signature plus the stops' recorded dock UTs, the loop start (the
        // non-stop docks are read after it), the loop end (a one-stop route's dock) and the
        // depot the route starts at. Null
        // for a route with no stop or no backing tree.
        private static RouteIntermediateStopRender ResolveIntermediateStopRender(Route route)
        {
            double loopStartUT = TrimmedLoopStartUT(route);
            bool trimmedStart = !double.IsNaN(loopStartUT);
            if (!trimmedStart)
                loopStartUT = Math.Max(route.RecordedOriginUndockUT, 0.0);
            if (route.Stops == null || route.Stops.Count == 0
                || string.IsNullOrEmpty(route.BackingMissionTreeId))
                return null;
            RecordingTree tree = RouteTreeGuard.FindCommittedTree(route.BackingMissionTreeId);
            var sb = new System.Text.StringBuilder(ComputeTopologySignature(tree));
            for (int i = 0; i < route.Stops.Count; i++)
                sb.Append('|').Append((route.Stops[i]?.RecordedDockUT ?? -1.0).ToString("R", CultureInfo.InvariantCulture));
            sb.Append("|start=").Append(loopStartUT.ToString("R", CultureInfo.InvariantCulture))
              .Append("|end=").Append(route.RecordedDockUT.ToString("R", CultureInfo.InvariantCulture));
            RouteEndpoint? originDepot = route.IsKscOrigin || route.IsHarvestOrigin || route.Origin.VesselPersistentId == 0
                ? (RouteEndpoint?)null
                : route.Origin;
            if (originDepot.HasValue)
                sb.Append("|depot=").Append(originDepot.Value.VesselPersistentId.ToString(CultureInfo.InvariantCulture));
            string signature = sb.ToString();
            if (route.IntermediateStopRenderCache != null
                && string.Equals(signature, route.IntermediateStopRenderSignature, StringComparison.Ordinal))
                return route.IntermediateStopRenderCache;
            IList<RouteStop> renderStops = trimmedStart || route.Stops.Count == 1
                ? WithLastDockUT(route.Stops, route.RecordedDockUT)
                : route.Stops;
            List<double> droppedStopDockUTs = trimmedStart
                ? CollectDroppedStopDockUTs(tree, renderStops, loopStartUT)
                : CollectVisitRedockUTs(tree, renderStops, loopStartUT);
            var routeExcludedKeys = new HashSet<string>(StringComparer.Ordinal);
            if (route.ExcludedIntervalKeys != null)
                routeExcludedKeys.UnionWith(route.ExcludedIntervalKeys);
            if (route.AutoExcludedNewIntervalKeys != null)
                routeExcludedKeys.UnionWith(route.AutoExcludedNewIntervalKeys);
            RouteIntermediateStopRender derived =
                ComputeIntermediateStopRender(tree, renderStops, route.Id, droppedStopDockUTs, routeExcludedKeys,
                    originDepot);
            route.IntermediateStopRenderCache = derived;
            route.IntermediateStopRenderSignature = signature;
            return derived;
        }

        /// <summary>From the route's first recorded dock to its last one, 0 with one stop. Pure.</summary>
        internal static double StopsApartSeconds(Route route)
        {
            double first = double.PositiveInfinity, last = double.NegativeInfinity;
            for (int i = 0; route.Stops != null && i < route.Stops.Count; i++)
                if (route.Stops[i] != null && route.Stops[i].RecordedDockUT >= 0.0)
                {
                    first = Math.Min(first, route.Stops[i].RecordedDockUT);
                    last = Math.Max(last, route.Stops[i].RecordedDockUT);
                }
            return last > first ? last - first : 0.0;
        }

        /// <summary>Whether the flight of <paramref name="route"/> gets further ships once their launches count
        /// (<see cref="Route.ShipsFromUT"/>): only a trip from one planet, or one of its moons, to another has several
        /// at once. Everything round one planet keeps one, a trip between two of its moons too (owner 2026-12-24).
        /// Pure.</summary>
        internal static bool MayHaveFurtherShips(Route route, in GhostPlaybackLogic.LoopUnit unit, IBodyInfo bodies) =>
            MissionLoopUnitBuilder.PlannedShips(unit, StopsApartSeconds(route), out _, out _) > 1
                && Reaim.OrbitArrivalTurn.IsSystemRoot(unit.ReaimPlan?.CommonAncestor, bodies.ReferenceBodyName);

        /// <summary>
        /// Hands a run back to the start station, or on to one other station, to the ladder, which
        /// times each launch's waits (no fixed cut): the docked wait at the destination and, for a
        /// run on, the dock at the next station, which every launch waits there for. A stay there with no
        /// whole recorded lap can still wait, the clock holding while the docked pair goes round; a
        /// way back flies one as recorded.
        /// Changes nothing for every other plan. Pure.
        /// </summary>
        internal static void HandOverWaits(RouteStayCutPlan plan, uint destinationPid, Mission mission)
        {
            if (plan == null || (!plan.ReturnsToStart && plan.NextStation == null))
                return;
            mission.RouteGoesBack = plan.ReturnsToStart;
            RouteDockedStay wait = plan.ReturnsToStart ? plan.ReturnStay : plan.NextStay;
            if (wait != null)
                mission.RouteLadderStay = new StationLadderStay
                {
                    StationPid = destinationPid,
                    StartUT = wait.OnRailsStartUT,
                    EndUT = wait.OnRailsEndUT,
                    LapSeconds = wait.OnRailsLapSeconds,
                    HoldUT = plan.ReturnsToStart || wait.WholeLaps > 0 ? 0.0 : wait.OnRailsHoldUT,
                };
            mission.RouteNextDockUT = plan.ReturnsToStart ? double.NaN : plan.NextStation.DockUT;
        }

        /// <summary>
        /// The docked time the loop of <paramref name="route"/> can leave out, cached on the route
        /// under the same key as its middle-stop render (tree topology, stops, loop start and end)
        /// plus the start floor and the number of intervals the mission leaves out. Null when the
        /// source tree is not committed (yet) or a body does not resolve: nothing is known then,
        /// which is not the same as "no cut". This runs every rendered frame, so an unresolved
        /// body is remembered (<see cref="Route.StayCutPlanMissingBody"/>) and the read repeats
        /// only once that body resolves or the key changes. A read that throws gives a plan
        /// without cuts under the same key. One Info line per derivation.
        /// </summary>
        private static void ResolveStayCutPlan(Route route, Mission mission, double timedDockUT)
        {
            if (string.IsNullOrEmpty(route.IntermediateStopRenderSignature))
            {
                ClearStayCutPlan(route);
                return;
            }
            CultureInfo ic = CultureInfo.InvariantCulture;
            string signature = route.IntermediateStopRenderSignature
                + "|floor=" + route.SpanStartFloorUT.ToString("R", ic)
                + "|excluded=" + mission.ExcludedIntervalKeys.Count.ToString(ic)
                + "|timed=" + timedDockUT.ToString("R", ic);
            IBodyInfo bodies = RouteOrchestrator.LoopUnitBodyInfoForTesting ?? FlightGlobalsBodyInfo.Instance;
            if (string.Equals(signature, route.StayCutPlanSignature, StringComparison.Ordinal)
                && (route.StayCutPlan != null || !BodyResolves(bodies, route.StayCutPlanMissingBody)))
                return;
            ClearStayCutPlan(route);
            RecordingTree tree = RouteTreeGuard.FindCommittedTree(route.BackingMissionTreeId);
            if (tree == null)
                return;
            route.StayCutPlanSignature = signature;
            string missingBody = null;
            List<RouteDockedStay> stays;
            double loopStartUT, loopEndUT;
            try
            {
                stays = ReadDockedStays(route, tree, mission.ExcludedIntervalKeys,
                    bodies.GravParameter, bodies.RotationPeriod,
                    body =>
                    {
                        if (BodyResolves(bodies, body))
                            return bodies.Radius(body);
                        missingBody = body;
                        return double.NaN;
                    },
                    out loopStartUT, out loopEndUT);
                if (missingBody == null)
                {
                    route.StayCutPlan = RouteStayCuts.Plan(
                        stays, loopStartUT, loopEndUT, timedDockUT, StationLadder.NextStationWaitsEnabled);
                    route.StayLoopCuts = ToLoopCuts(route.StayCutPlan.Cuts);
                }
            }
            catch (Exception ex)
            {
                route.StayCutPlan = new RouteStayCutPlan();
                route.StayLoopCuts = null;
                ParsekLog.WarnRateLimited(Tag, "stay-cuts-failed-" + (route.Id ?? ""),
                    $"Docked stay cuts: id={route.Id ?? "<none>"} not read, the recorded run is kept: " +
                    $"{ex.GetType().Name}: {ex.Message}", 60.0);
                return;
            }
            if (missingBody != null)
            {
                route.StayCutPlanMissingBody = missingBody;
                ParsekLog.Info(Tag,
                    $"Docked stay cuts: id={route.Id ?? "<none>"} not read yet - a body does not resolve ({missingBody})");
                return;
            }
            if (stays.Count > 0)
                ParsekLog.Info(Tag, RouteStayCuts.FormatLogLine(route.Id, loopStartUT, loopEndUT, route.StayCutPlan));
        }

        private static bool BodyResolves(IBodyInfo bodies, string body)
        {
            try
            {
                return bodies.Radius(body) > 0.0;
            }
            catch (Exception)
            {
                return false;
            }
        }

        /// <summary>Forgets the docked stay plan of <paramref name="route"/>; the next backing
        /// mission derives it again.</summary>
        internal static void ClearStayCutPlan(Route route)
        {
            route.StayCutPlan = null;
            route.StayCutPlanSignature = null;
            route.StayCutPlanMissingBody = null;
            route.StayLoopCuts = null;
        }

        private static IReadOnlyList<GhostPlaybackLogic.LoopCut> ToLoopCuts(List<RouteStayCut> cuts)
        {
            if (cuts.Count == 0)
                return null;
            var loopCuts = new List<GhostPlaybackLogic.LoopCut>(cuts.Count);
            for (int i = 0; i < cuts.Count; i++)
                loopCuts.Add(new GhostPlaybackLogic.LoopCut
                {
                    StartUT = cuts[i].StartUT,
                    LengthSeconds = cuts[i].LengthSeconds
                });
            return loopCuts;
        }

        /// <summary>
        /// The docked stays inside the run of a STORED route (<see cref="RouteDockedStays.ReadStored"/>):
        /// the cargo windows on the transport's own line, and the rest of the run as the loop
        /// draws it, that is the intervals of <paramref name="tree"/> left after
        /// <paramref name="excludedIntervalKeys"/> (the backing mission's own set) and the route's
        /// start floor. <paramref name="spanStartUT"/> is where that loop starts and
        /// <paramref name="spanEndUT"/> the route's last dock. Empty when the tree, the dock or
        /// the selection does not resolve. Pure.
        /// </summary>
        internal static List<RouteDockedStay> ReadDockedStays(
            Route route, RecordingTree tree, ICollection<string> excludedIntervalKeys,
            Func<string, double> bodyGravParameter, Func<string, double> bodyRotationPeriod,
            Func<string, double> bodyRadius, out double spanStartUT, out double spanEndUT)
        {
            spanStartUT = double.NaN;
            spanEndUT = double.NaN;
            var none = new List<RouteDockedStay>();
            if (route?.Stops == null || tree?.Recordings == null)
                return none;
            HashSet<string> transportLine = ResolveTransporterLine(tree, route.RecordedDockUT, out _);
            if (transportLine == null)
                return none;
            MissionStructure structure = MissionStructureBuilder.Build(tree);
            var recordings = new List<Recording>(tree.Recordings.Values);
            Dictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow> windows =
                MissionMemberWindows.ComputeTrimmedMemberWindows(
                    MissionThroughLineBuilder.Build(structure), MissionCompositionBuilder.Build(structure),
                    recordings, excludedIntervalKeys, CountingIndexOf(recordings), out _, out _, route.SpanStartFloorUT);
            if (windows.Count == 0)
                return none;
            var drawn = new List<RouteDrawnStretch>(windows.Count);
            spanStartUT = double.PositiveInfinity;
            spanEndUT = route.RecordedDockUT;
            foreach (KeyValuePair<int, GhostPlaybackLogic.LoopUnit.MemberWindow> kv in windows)
            {
                spanStartUT = Math.Min(spanStartUT, kv.Value.StartUT);
                drawn.Add(new RouteDrawnStretch
                {
                    Recording = recordings[kv.Key],
                    StartUT = kv.Value.StartUT,
                    EndUT = kv.Value.EndUT
                });
            }
            return RouteDockedStays.ReadStored(route.Stops, tree.Recordings, transportLine, drawn,
                spanStartUT, spanEndUT, bodyGravParameter, bodyRotationPeriod, bodyRadius,
                endpoint => IsStartStation(route, endpoint));
        }

        // Topology signature over the backing tree: the BranchPoints/Recordings
        // counts (mirroring the per-tree fold in
        // MissionLoopUnitBuilder.BuildSignature) PLUS rolling ordinal hashes of
        // the recording ids and branch-point ids (BuildSignature hashes a
        // stably-ordered committed list; here we rely on Dictionary.Keys
        // enumeration order being stable for an UNMUTATED instance on net472 -
        // any order change implies a mutation that SHOULD re-derive, and a
        // spurious re-derivation with an equal output is SetEquals-compared and
        // logs nothing). Catches count-neutral mutations (e.g. a paired
        // discard + re-fly batched into one observation while the route was not
        // ghost-driving). "<no-tree>" when the tree is not committed (yet), so
        // the cache re-derives once when it appears. Internal (M-MIS-11 item 1):
        // the orchestrator's loop-unit cache reuses this EXACT signature scheme
        // rather than inventing a second one. A tree with a merged Re-Fly adds its supersede rows:
        // the docked stays and the dropped sides are read over the attempt that counts.
        internal static string ComputeTopologySignature(RecordingTree tree)
        {
            if (tree == null)
                return "<no-tree>";
            var ic = CultureInfo.InvariantCulture;
            int recCount = 0;
            int recHash = 17;
            if (tree.Recordings != null)
            {
                foreach (string id in tree.Recordings.Keys)
                {
                    unchecked { recHash = recHash * 31 + StringComparer.Ordinal.GetHashCode(id ?? ""); }
                    recCount++;
                }
            }
            int bpCount = 0;
            int bpHash = 17;
            if (tree.BranchPoints != null)
            {
                for (int i = 0; i < tree.BranchPoints.Count; i++)
                {
                    unchecked { bpHash = bpHash * 31 + StringComparer.Ordinal.GetHashCode(tree.BranchPoints[i]?.Id ?? ""); }
                    bpCount++;
                }
            }
            return bpCount.ToString(ic) + "/" + recCount.ToString(ic) + "/"
                 + bpHash.ToString(ic) + "/" + recHash.ToString(ic)
                 + MissionCountingFlight.Signature(
                     tree, EffectiveState.CurrentSupersedesOrEmpty(), EffectiveState.CurrentSupersedeStateVersion());
        }
    }
}
