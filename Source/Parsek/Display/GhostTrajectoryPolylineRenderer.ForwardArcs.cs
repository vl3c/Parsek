using System;
using System.Collections.Generic;
using UnityEngine;
using Vectrosity;

namespace Parsek.Display
{
    // Forward legs and arcs: the arc cache key, the forward-leg gate, chain-run member collection, the descent-transfer data-end clamp and forward-arc segment selection.
    internal static partial class GhostTrajectoryPolylineRenderer
    {
        internal static string ForwardArcDictKey(string recordingId, bool boundaryOverlapSecondary)
            => (boundaryOverlapSecondary && !string.IsNullOrEmpty(recordingId))
                ? recordingId + ForwardSecondaryCacheSuffix
                : recordingId;

        /// <summary>
        /// Forward-window overlap leg-gate (Step 3 B', forward-trajectory-render plan): should this
        /// non-orbital leg be drawn as part of the FORWARD chain ahead of the icon? True when the leg's
        /// recorded [<paramref name="legStartUT"/>, <paramref name="legEndUT"/>] span OVERLAPS the forward
        /// render window <c>(<paramref name="forwardWindowStartUT"/>, <paramref name="forwardStopUT"/>]</c>
        /// AND the leg is NOT the CURRENT leg (the one already drawn in full by the head-gated current-leg
        /// pass via <see cref="ShouldDrawLegAtHeadUT"/>). Excluding the current leg keeps the forward pass
        /// PURELY ADDITIVE: the current element renders exactly as today (and publishes ownership exactly as
        /// today), and the forward legs only extend the line ahead. An empty forward range
        /// (<c>forwardStopUT &lt;= forwardWindowStartUT</c>, e.g. the icon sits on a full-loop closed orbit)
        /// draws no forward leg. Pure so the contract is xUnit-testable without Unity.
        /// </summary>
        /// <param name="legStartUT">Leg's first recorded UT.</param>
        /// <param name="legEndUT">Leg's last recorded UT.</param>
        /// <param name="forwardWindowStartUT">The current element's startUT (window lower bound).</param>
        /// <param name="forwardStopUT">The forward stop UT (window upper bound, exclusive of the next-SOI /
        /// full-loop element).</param>
        /// <param name="headUT">The ghost's current playback UT, used to identify and EXCLUDE the current
        /// leg (drawn by the head-gated pass).</param>
        internal static bool ShouldDrawForwardLeg(
            double legStartUT, double legEndUT,
            double forwardWindowStartUT, double forwardStopUT, double headUT)
        {
            // Empty forward range -> nothing forward to draw.
            if (forwardStopUT <= forwardWindowStartUT) return false;
            // The current leg is already drawn in full by the head-gated pass; never double-draw it here.
            if (ShouldDrawLegAtHeadUT(legStartUT, legEndUT, headUT)) return false;
            // Overlap test against the half-open forward window (legStart < stop && legEnd > windowStart).
            return legStartUT < forwardStopUT && legEndUT > forwardWindowStartUT;
        }

        /// <summary>
        /// PURE draw stop (owner ruling 2026-12-01, option B): the forward pass draws the element the
        /// ghost is on plus the non-orbital stretch right after it (the climb to orbit, a burn, the
        /// descent to the ground), never a future orbit or transfer arc. Returns the start of the
        /// first ORBIT that begins after <paramref name="headUT"/>, or <paramref name="runStopUT"/>
        /// when that comes first or none exists. Two kinds of later segment are not a new orbit and
        /// never stop the line: a conic whose periapsis is below the surface (a suborbital coast or
        /// descent heading for the ground, recorded or predicted alike), and a segment that is the
        /// same orbit as the one the head is on (a predicted continuation of the current coast,
        /// which coalescing keeps apart from the recorded fragment). Assumes a time-sorted list. A
        /// NaN head leaves the run stop unchanged.
        /// </summary>
        internal static double ResolveDrawStopUT(
            IReadOnlyList<OrbitSegment> segments, double headUT, double runStopUT,
            BodySurfaceProvider surface)
        {
            if (segments == null || double.IsNaN(headUT)) return runStopUT;
            bool haveCurrent = false;
            OrbitSegment current = default(OrbitSegment);
            for (int i = 0; i < segments.Count; i++)
            {
                OrbitSegment seg = segments[i];
                if (seg.endUT <= seg.startUT) continue;
                if (seg.startUT <= headUT)
                {
                    // Passed, or the one the ghost is on (kept to recognise its continuation).
                    if (headUT < seg.endUT)
                    {
                        current = seg;
                        haveCurrent = true;
                    }
                    continue;
                }
                if (seg.startUT >= runStopUT) break;
                if (IsOrbitSegmentBelowSurface(seg, surface)) continue; // heading for the ground
                if (haveCurrent && TrajectoryMath.AreOrbitSegmentsEquivalentForMapDisplay(current, seg))
                {
                    current = seg; // the same orbit continues
                    continue;
                }
                return seg.startUT;
            }
            return runStopUT;
        }

        /// <summary>What the forward pass draws this frame (design-map-lines-by-section.md 3.1,
        /// 3.2): whether it goes on at all, the window <c>[From, Stop]</c> its legs, arcs and seam
        /// bridges read, and the inputs of every leg clip of the run (<see cref="DecideRunLegClip"/>):
        /// the head's group (null on a fallback), whether an ellipse stands for the head's stay
        /// this frame, and the run's data end. One value per run per frame, so the head's leg
        /// and the legs ahead read the answer that decided the window.</summary>
        internal struct ForwardRunWindow
        {
            public bool Draw;
            public double From;
            public double Stop;
            public bool FromProfile;
            public MapLineGroup Group;
            public bool StayEllipse;
            public double RunDataEndUT;
        }

        /// <summary>
        /// PURE window decision of the forward pass (design-map-lines-by-section.md 3.1). A head
        /// before the run's data never draws. With no <paramref name="group"/> it is today's
        /// window exactly: no draw unless <paramref name="window"/> has a forward range, then from
        /// <see cref="ForwardRenderWindow.ResolveDrawFromUT"/> to <see cref="ResolveDrawStopUT"/>.
        /// With a group no other early return fires (<see cref="MapLineGroups.KeepsForwardRun"/>)
        /// and the window is <see cref="MapLineGroups.ResolveMapDrawWindow"/>'s: from the head to
        /// the group's drawing stop, clamped to <paramref name="runDataEndUT"/>. The C4 descent
        /// clamp is the caller's, applied after.
        ///
        /// The leg clip's inputs (3.2) ride on the answer: the group, the run data end, and
        /// <c>StayEllipse</c>, true when a full ellipse stands for the head's stay this frame:
        /// the head sits on a stored conic that spans a full period (today's
        /// <c>IconOnClosedOrbit</c>: stock's line over a period or more, or the forward pass's
        /// current arc of a ghost with no map vessel, sampled over the same span), or
        /// <paramref name="stockLineFullAtHead"/> (step 6: the arc Prefix draws the stock line
        /// that holds the head as its full ellipse, <see cref="DecideStockLineFullAtHead"/>).
        /// A run that does not draw carries no group, so its legs draw as today.
        /// </summary>
        internal static ForwardRunWindow DecideForwardRunWindow(
            ForwardRenderWindow.ForwardWindow window, MapLineGroup group,
            IReadOnlyList<OrbitSegment> windowSegs, double headUT, double runDataEndUT,
            BodySurfaceProvider surface, bool stockLineFullAtHead = false)
        {
            if (window.Reason == ForwardRenderWindow.ForwardStopReason.BeforeDataStart
                || !MapLineGroups.KeepsForwardRun(group, window.HasForwardRange))
                return new ForwardRunWindow
                {
                    Draw = false, From = double.NaN, Stop = double.NaN, RunDataEndUT = runDataEndUT,
                };
            double fallbackFrom = double.NaN;
            double fallbackStop = double.NaN;
            if (group == null)
            {
                fallbackFrom = ForwardRenderWindow.ResolveDrawFromUT(window.RunStartUT, headUT);
                fallbackStop = ResolveDrawStopUT(windowSegs, headUT, window.StopUT, surface);
            }
            MapDrawWindow w = MapLineGroups.ResolveMapDrawWindow(
                group, headUT, fallbackFrom, fallbackStop, runDataEndUT);
            return new ForwardRunWindow
            {
                Draw = true, From = w.From, Stop = w.Stop, FromProfile = w.FromProfile,
                Group = group, RunDataEndUT = runDataEndUT,
                StayEllipse = group != null
                    && (window.Reason == ForwardRenderWindow.ForwardStopReason.IconOnClosedOrbit
                        || stockLineFullAtHead),
            };
        }

        /// <summary>
        /// PURE: is the stock line that holds the head drawn as its full ellipse this frame
        /// (design-map-lines-by-section.md 3.3, step 6)? The one decision for the stay: the
        /// forward pass stores its answer (the vessel's pid) and the arc Prefix follows it, so the
        /// line and the head's leg never disagree. Read on the conic the proto line is built
        /// from: the map display's conic at the head in the member's own segments
        /// (<see cref="TrajectoryMath.TryGetOrbitWindowForMapDisplay"/>, the rule the visible
        /// bounds use, so a head in a brief gap between equivalent conics reads the conic before
        /// it), under the visible bounds (<paramref name="boundsFound"/>, read only, holding the
        /// head) and the vessel's fallback facts (<paramref name="facts"/>, the arc Prefix's).
        /// True when <see cref="MapLineGroups.ResolveGhostArcClip"/> with the head's group answers
        /// <see cref="MapArcClipMode.FullEllipse"/>: a bound, clear ellipse in an orbit group, or
        /// a line stored over a period or more. False with no group, a fallback fact, no bounds
        /// holding the head, no map display conic at the head, or no body facts for its body.
        /// When true, <paramref name="staySma"/> / <paramref name="stayEcc"/> are the shape of the
        /// conic it read, which the arc Prefix compares with the live orbit before it draws the
        /// stay whole (<see cref="MapLineGroups.IsSameConicShape"/>); NaN otherwise.
        /// </summary>
        internal static bool DecideStockLineFullAtHead(MapLineGroup group, List<OrbitSegment> memberSegs,
            double headUT, MapLineGroups.ArcPidFacts facts, bool boundsFound, double boundsStartUT,
            double boundsEndUT, Func<string, RecordingOptimizer.BodyFacts> bodyFacts,
            out double staySma, out double stayEcc)
        {
            staySma = double.NaN;
            stayEcc = double.NaN;
            if (group == null || memberSegs == null || bodyFacts == null) return false;
            if (MapLineGroups.ArcFallbackReason(facts, true, headUT, headUT) != null) return false;
            if (!boundsFound || !(headUT >= boundsStartUT && headUT < boundsEndUT)) return false;
            if (!TrajectoryMath.TryGetOrbitWindowForMapDisplay(memberSegs, headUT, out OrbitSegment s,
                    out _, out _, out _, out _, out _))
                return false;
            RecordingOptimizer.BodyFacts f = bodyFacts(s.bodyName);
            if (!f.Known) return false;
            bool hyperbolic = s.eccentricity > 1.0;
            double period = !hyperbolic && s.semiMajorAxis > 0 && f.GravParameter > 0
                ? 2.0 * Math.PI * Math.Sqrt(s.semiMajorAxis * s.semiMajorAxis * s.semiMajorAxis / f.GravParameter)
                : double.NaN;
            bool boundClear = MapLineGroups.IsStayConic(group, s.semiMajorAxis, s.eccentricity, f.Radius,
                f.AtmosphereDepth, f.SoiRadius);
            if (MapLineGroups.ResolveGhostArcClip(boundsStartUT, boundsEndUT, headUT, group, period,
                    hyperbolic, boundClear).Mode != MapArcClipMode.FullEllipse)
                return false;
            staySma = s.semiMajorAxis;
            stayEcc = s.eccentricity;
            return true;
        }

        /// <summary>
        /// PURE leg clip of a run (design-map-lines-by-section.md 3.2): the part of one traced
        /// leg to draw, from the run's <see cref="ForwardRunWindow"/> (the answer that decided its
        /// window this frame) through <see cref="MapLineGroups.ResolveLegClip"/>, with the stop
        /// read from the same group and data end as the window's. The head's leg
        /// (<paramref name="headOnLeg"/>) always draws, from the head (or as its bracket pair
        /// when an ellipse stands for the stay); a leg ahead may not draw (behind the head, past
        /// the stop, or a same-orbit coast inside a stay drawn as an ellipse). With no group it
        /// is the whole leg, today's draw. NaN bounds are the leg's own ends.
        /// </summary>
        internal static MapLegClip DecideRunLegClip(ForwardRunWindow run, bool headOnLeg,
            double legStartUT, double legEndUT, double headUT)
            => MapLineGroups.ResolveLegClip(run.Group, run.StayEllipse, headOnLeg, legStartUT, legEndUT,
                headUT, headUT, headUT, run.RunDataEndUT);

        /// <summary>
        /// The order the forward pass asks a chain run's members for the head's group (design
        /// 2.6): the first member whose span holds <paramref name="headUT"/>, then every other
        /// member in run order. Clear-and-fill into <paramref name="candidates"/>; pure and
        /// allocation-free (the renderer passes its per-frame scratch).
        /// </summary>
        internal static void CollectMapGroupCandidates(
            IReadOnlyList<(int index, Recording rec)> members, double headUT, List<MapGroupCandidate> candidates)
        {
            if (candidates == null) return;
            candidates.Clear();
            int n = members?.Count ?? 0;
            int headMember = -1;
            for (int mi = 0; mi < n; mi++)
            {
                Recording rec = members[mi].rec;
                if (rec != null && headUT >= rec.StartUT && headUT <= rec.EndUT)
                {
                    headMember = mi;
                    break;
                }
            }
            if (headMember >= 0)
                candidates.Add(new MapGroupCandidate(members[headMember].rec.TreeId, members[headMember].rec.RecordingId));
            for (int mi = 0; mi < n; mi++)
            {
                Recording rec = members[mi].rec;
                if (mi == headMember || rec == null) continue;
                candidates.Add(new MapGroupCandidate(rec.TreeId, rec.RecordingId));
            }
        }

        /// <summary>
        /// The loop facts of a chain run this frame (design-map-lines-by-section.md 2.8): a loop
        /// unit naming any member (<c>LoopUnit</c>: a mission loop unit, a re-aim unit, a supply
        /// route's backing unit; the live set, so a unit before its first instance is not one),
        /// any member on a loop clock of its own or its loop-synced parent's (<c>Loop</c>,
        /// <see cref="IsOnOwnOrSyncedLoopClock"/>), and, for a looped run without a unit, an
        /// overlap recording (<c>Overlap</c>). Every overlap recording loops (both halves of the
        /// predicate test <c>ShouldLoopPlayback</c>), so the overlap fact is asked only of a
        /// looped member, through <see cref="GhostMapPresence.IsStandaloneOverlapRecording"/> (the
        /// predicate itself, or its allocation-free twin for an auto-queue loop). Read every frame
        /// for every forward run, so a loop toggled after the groups were built falls back the
        /// same frame (C7). Pure and allocation-free.
        /// </summary>
        internal static MapGroupFrameFacts ResolveRunLoopFacts(
            IReadOnlyList<(int index, Recording rec)> members,
            GhostPlaybackLogic.LoopUnitSet loopUnits, IReadOnlyList<Recording> committed)
        {
            var facts = new MapGroupFrameFacts();
            int n = members?.Count ?? 0;
            for (int mi = 0; mi < n; mi++)
            {
                (int index, Recording rec) member = members[mi];
                if (member.rec == null) continue;
                if (loopUnits != null && loopUnits.TryGetUnitForMember(member.index, out _))
                    facts.LoopUnit = true;
                if (!facts.Loop && IsOnOwnOrSyncedLoopClock(member.rec, member.index, committed, loopUnits))
                    facts.Loop = true;
            }
            if (facts.LoopUnit || !facts.Loop) return facts;
            for (int mi = 0; mi < n && !facts.Overlap; mi++)
            {
                (int index, Recording rec) member = members[mi];
                if (member.rec == null || !member.rec.LoopPlayback) continue;
                if (GhostMapPresence.IsStandaloneOverlapRecording(member.rec, member.index, committed))
                    facts.Overlap = true;
            }
            return facts;
        }

        /// <summary>
        /// Does this member replay on a loop clock that is not a loop unit's (2.8)? Its own
        /// loop (<see cref="GhostPlaybackEngine.ShouldLoopPlayback"/>: the Recordings-tab loop
        /// with any interval unit, auto included, overlapping or not, in every cycle including
        /// the first: cycle 0 is a loop cycle to the engine and to the standalone loop clock,
        /// which hides the ghost before its schedule start), or a loop-synced child whose parent
        /// loops or is a live unit member (the parent half of
        /// <see cref="GhostPlaybackLogic.ResolveLoopingLike"/>, the engine's
        /// <c>TryUpdateLoopSyncedDebris</c> dispatch). A loop that is switched off, or set on a
        /// trajectory too short to loop, plays at its recorded time and answers false.
        /// Allocation-free.
        /// </summary>
        internal static bool IsOnOwnOrSyncedLoopClock(
            Recording rec, int index, IReadOnlyList<Recording> committed,
            GhostPlaybackLogic.LoopUnitSet loopUnits)
        {
            if (rec == null) return false;
            if (GhostPlaybackEngine.ShouldLoopPlayback(rec)) return true;
            int parentIdx = rec.LoopSyncParentIdx;
            if (committed == null || parentIdx < 0 || parentIdx >= committed.Count || parentIdx == index)
                return false;
            Recording parent = committed[parentIdx];
            if (parent == null) return false;
            return GhostPlaybackEngine.ShouldLoopPlayback(parent)
                || (loopUnits != null && loopUnits.IsMember(parentIdx));
        }

        /// <summary>
        /// Chain-aware run membership (playtest-4 chain-boundary fix): the recordings whose legs/arcs
        /// participate in ONE render run. A chain (shared <c>Recording.ChainId</c>) splits one logical
        /// flight across multiple recordings at handoff seams, so a run computed over a single member
        /// cannot span the seam: a launch segment that hands off before reaching orbit carries ZERO
        /// OrbitSegments (no window at all while the icon rides it, so the ascent leg draws alone), and
        /// after the handoff the next member's run only reaches its OWN legs (the ascent leg vanishes) -
        /// exactly the playtest-4 symptom. Returns every committed member of <paramref name="rec"/>'s
        /// chain ordered by StartUT (chain members partition one shared recorded-UT axis, so run-window
        /// boundaries computed over the concatenated effective segments are directly comparable), or just
        /// <paramref name="rec"/> itself for a standalone recording. Fills the caller's scratch list
        /// (clear-and-fill, per-frame hot path). Pure; xUnit-testable without Unity.
        /// </summary>
        internal static void CollectChainRunMembers(
            IReadOnlyList<Recording> committed, Recording rec, int recordingIndex,
            List<(int index, Recording rec)> members,
            GhostPlaybackLogic.LoopUnitSet loopUnits = null)
        {
            if (members == null) return;
            members.Clear();
            if (rec == null) return;
            if (!rec.IsChainRecording || committed == null)
            {
                // DESCENT TRIGGER: a standalone (chain=none) descent member must NOT be added to the run -
                // it is drawn solely by its own trigger-gated primary pass at the re-anchored head. The
                // chain-member exclusion loop below never runs for a non-chain rec, so the exclusion has to
                // be applied on this direct-add path too (the live leak: a chain=none descent member like
                // "Merger Kerman" drew its descent leg on the visible member's loop clock). Leave members
                // empty for it. A non-descent standalone recording is unaffected (guard false).
                if (!IsDescentTriggerMember(recordingIndex, loopUnits))
                    members.Add((recordingIndex, rec));
                return;
            }
            for (int i = 0; i < committed.Count; i++)
            {
                var m = committed[i];
                if (m == null || string.IsNullOrEmpty(m.RecordingId)) continue;
                if (!string.Equals(m.ChainId, rec.ChainId, StringComparison.Ordinal)) continue;
                // DESCENT TRIGGER: a descent-set member renders ONLY via its own trigger-gated primary pass
                // (hidden during the loiter, drawn at the re-anchored head during its rotation-aligned window).
                // Exclude it from the chain RUN entirely: the run draws sibling members' body-fixed legs against
                // the VISIBLE (transfer) member's LOOP-CLOCK head, so a descent member left in the run would draw
                // its descent line on the loop clock every pass over its recorded slot - desynced from the
                // trigger-controlled icon (the descent line painted on the loiter while the icon still waits).
                // Its legs AND arcs stay out of the run, matching the descent member's intended full hide.
                if (IsDescentTriggerMember(i, loopUnits))
                    continue;
                members.Add((i, m));
            }
            if (members.Count == 0)
            {
                // Defensive: rec itself was not in the committed list (caller passed a detached
                // recording) - fall back to the single-member run so the pass still works.
                // Mirror the exclusion: never re-add a descent-trigger member here either (a
                // chain=none descent member reaches this fallback because the chain-member loop
                // above matched none, and re-adding it would draw its descent leg on the run's
                // loop-clock head - exactly the leak the descent member's own trigger-gated
                // primary pass already covers). Leave members empty so its legs/arcs/bridges
                // stay out of the run.
                if (!IsDescentTriggerMember(recordingIndex, loopUnits))
                    members.Add((recordingIndex, rec));
                return;
            }
            members.Sort((a, b) => a.rec.StartUT.CompareTo(b.rec.StartUT));
        }

        /// <summary>
        /// True when committed index <paramref name="index"/> is a descent-set member of a re-aim looped
        /// arrival (its owning unit <see cref="GhostPlaybackLogic.LoopUnit.HasDescentTrigger"/> and the index
        /// is in its descent set). A descent member renders ONLY via its own trigger-gated primary pass (drawn
        /// at the re-anchored rotation-aligned head, hidden during the loiter); it must be kept out of EVERY
        /// forward-run leg/arc/bridge path, which all draw against the VISIBLE member's raw LOOP-CLOCK head and
        /// would otherwise paint the descent line on the loiter while the icon still waits. The single seam for
        /// the three forward-run exclusion sites (chain run membership, the head-leg bridge candidate, and the
        /// per-member run loop) so they cannot drift apart. <c>loopUnits == null</c> / non-member / no descent
        /// trigger -> false (byte-identical to the no-trigger path). Pure; xUnit-testable without Unity.
        /// </summary>
        internal static bool IsDescentTriggerMember(int index, GhostPlaybackLogic.LoopUnitSet loopUnits)
        {
            return loopUnits != null
                && loopUnits.TryGetUnitForMember(index, out GhostPlaybackLogic.LoopUnit du)
                && du.HasDescentTrigger && du.IsDescentMember(index);
        }

        /// <summary>
        /// Clamp B (re-aim descent trigger): cap a forward-run window's <paramref name="chainDataEndUT"/> at the
        /// unit's SHIFTED parking-conic end (<c>RecordedDeorbitUT + CaptureShiftSeconds</c>, captureShift NEGATIVE)
        /// when <paramref name="recordingIndex"/> is the DESTINATION transfer member
        /// (<see cref="GhostPlaybackLogic.LoopUnit.TransferMemberIndex"/>) of a descent-trigger
        /// unit. PR #1177 shifts that member's destination parking conics ~|captureShift| EARLIER to meet the
        /// early-arriving re-aimed transfer, so the rendered conics end at <c>deorbit+captureShift</c>. Leaving the
        /// forward-run window at the UNSHIFTED <c>rec.EndUT</c> (~the seam, ~|captureShift| later) lets the
        /// <see cref="ForwardRenderWindow"/> past-end branch (<c>currentUT &lt;= dataEndUT + 1</c>) fire once the
        /// loiter icon passes the shifted conic end and paint the member's OWN unshifted recorded approach tail
        /// plus a ~|captureShift|-gap bridge — the spurious "second path" the icon cannot follow. Capping at the
        /// shifted conic end makes that guard FAIL the moment the icon leaves the shifted conic, killing the leak;
        /// the shifted parking conic the icon rides is untouched. Byte-identical (returns
        /// <paramref name="chainDataEndUT"/> unchanged) when: <paramref name="loopUnits"/> is null, the index is
        /// not a unit member, the unit has no descent trigger, the index is NOT the destination transfer member
        /// (the owner, every ride-along in a different/unshifted frame whose forward window must not be clipped at
        /// the transfer member's geometry, or a descent-set member whose line comes only from its own trigger-gated
        /// pass), RecordedDeorbitUT/CaptureShiftSeconds is NaN, captureShift is not negative, or the window already
        /// ends at/before the shifted conic end. Pure; xUnit-testable without Unity.
        /// </summary>
        internal static double ClampChainDataEndForDescentTransfer(
            double chainDataEndUT, int recordingIndex, GhostPlaybackLogic.LoopUnitSet loopUnits)
        {
            if (loopUnits != null
                && loopUnits.TryGetUnitForMember(recordingIndex, out GhostPlaybackLogic.LoopUnit unit)
                && unit.HasDescentTrigger && recordingIndex == unit.TransferMemberIndex
                && !double.IsNaN(unit.RecordedDeorbitUT) && !double.IsNaN(unit.CaptureShiftSeconds))
            {
                double shiftedConicEndUT = unit.RecordedDeorbitUT + unit.CaptureShiftSeconds;
                if (shiftedConicEndUT < unit.RecordedDeorbitUT && chainDataEndUT > shiftedConicEndUT)
                    return shiftedConicEndUT;
            }
            return chainDataEndUT;
        }

        /// <summary>
        /// Run-arc cache key (Step 3 Cache bullet): the run-arc VectorLine set is re-sampled only when the
        /// SELECTED segment set (the indices <see cref="SelectForwardArcSegmentIndices"/> returned) or the
        /// re-aim synodic WINDOW changes. Keying on the actual selected set (not currentElementIndex) is
        /// required by the revised run rule: with PAST arcs included, the same currentElementIndex maps to
        /// different selections as the icon crosses element boundaries within a run (the excluded current arc
        /// changes), so an index-only key would serve a stale arc set. The recorded segment geometry is
        /// static, but a re-aim window rollover swaps the EFFECTIVE geometry without changing the recorded
        /// segment count, so <paramref name="reaimWindowIndex"/> (the <c>ResolveEffectiveMapOrbitSegments</c>
        /// out window index, also the <c>ShadowRenderDriver.BuildChainSignature</c> discriminator) MUST be
        /// part of the key or a stale wrong-aimed arc would survive the rollover. The selected indices are
        /// emitted in ascending order (the selector scans ascending), so the key is order-stable. Pure;
        /// xUnit-testable.
        /// </summary>
        internal static string BuildForwardArcKey(
            List<int> selectedSegmentIndices, long reaimWindowIndex)
        {
            string indices = selectedSegmentIndices == null || selectedSegmentIndices.Count == 0
                ? "-"
                : string.Join(",", selectedSegmentIndices);
            return string.Format(System.Globalization.CultureInfo.InvariantCulture,
                "{0}|{1}", indices, reaimWindowIndex);
        }

        /// <summary>
        /// PURE forward-arc segment selector (Step 3 C). Given the EFFECTIVE (re-aim-resolved) orbit
        /// segments, the computed forward window <c>(<paramref name="forwardWindowStartUT"/>,
        /// <paramref name="forwardStopUT"/>]</c>, and the ghost's current <paramref name="headUT"/>, returns
        /// the INDICES of the segments to draw as FORWARD arcs ahead of the icon. A segment is selected when
        /// it:
        ///   - overlaps the forward window (<c>seg.startUT &lt; forwardStopUT &amp;&amp;
        ///     seg.endUT &gt; forwardWindowStartUT</c>),
        ///   - is NOT the segment the icon currently sits on (the CURRENT arc is drawn in full by the stock
        ///     <c>OrbitRenderer</c> + <c>GhostOrbitArcPatch</c>, so the forward pass must never double-draw
        ///     it - this keeps "the current element renders exactly as today"),
        ///   - is ABOVE the surface (<see cref="IsOrbitSegmentBelowSurface"/> false): a descent that dips
        ///     below the surface is drawn as a forward LEG (B'), not an arc (Step 3 / FIX #27),
        ///   - has a positive span (<c>endUT &gt; startUT</c>).
        /// An empty forward range (<c>forwardStopUT &lt;= forwardWindowStartUT</c>) selects nothing. Pure
        /// (the only KSP coupling, the below-surface test, is injected via <paramref name="surface"/>); the
        /// live Driver then samples each selected segment's Kepler conic. xUnit-testable.
        /// </summary>
        internal static List<int> SelectForwardArcSegmentIndices(
            List<OrbitSegment> effectiveSegments,
            double forwardWindowStartUT, double forwardStopUT, double headUT,
            BodySurfaceProvider surface, bool includeCurrentArc = false)
        {
            var indices = new List<int>();
            SelectForwardArcSegmentIndices(
                effectiveSegments, forwardWindowStartUT, forwardStopUT, headUT, surface, indices,
                includeCurrentArc);
            return indices;
        }

        /// <summary>
        /// PURE: should the forward pass draw the arc the head sits on itself? The current arc is
        /// left to stock's <c>OrbitRenderer</c>, which only exists when the recording has a map
        /// ProtoVessel. A recording that has none now (<paramref name="ghostPid"/> 0) and can never
        /// get one (the map-presence terminal gate refuses its ending: a crash, a landing) has no
        /// stock line at all, so its current coast went undrawn for the whole predicted tail.
        /// </summary>
        internal static bool ShouldForwardDrawCurrentArc(uint ghostPid, TerminalState? eligibilityTerminal)
        {
            return ghostPid == 0
                && !GhostMapPresence.IsTerminalStateEligibleForMapPresence(eligibilityTerminal);
        }

        /// <summary>
        /// Hot-path overload (forward-render review finding): fills the caller-provided
        /// <paramref name="indices"/> buffer (clear-and-fill) instead of allocating a fresh
        /// <c>List&lt;int&gt;</c> each call. The Driver's forward decide pass runs this once per
        /// leg-bearing committed recording per frame on the multi-ghost map path, so it reuses a single
        /// per-Driver scratch list to avoid sustained Gen-0 churn proportional to the ghost count. The
        /// allocating overload above wraps this for tests / one-shot callers. Pure selection logic is
        /// unchanged: same current-arc exclusion, below-surface skip, and half-open window overlap test.
        /// </summary>
        internal static void SelectForwardArcSegmentIndices(
            List<OrbitSegment> effectiveSegments,
            double forwardWindowStartUT, double forwardStopUT, double headUT,
            BodySurfaceProvider surface, List<int> indices, bool includeCurrentArc = false)
        {
            if (indices == null) return;
            indices.Clear();
            if (effectiveSegments == null) return;
            if (forwardStopUT <= forwardWindowStartUT) return;
            for (int i = 0; i < effectiveSegments.Count; i++)
            {
                var seg = effectiveSegments[i];
                if (seg.endUT <= seg.startUT) continue;
                // The CURRENT arc (icon's element) is drawn by stock; never forward-draw it,
                // unless there is no stock line for it (ShouldForwardDrawCurrentArc).
                if (!includeCurrentArc && headUT >= seg.startUT && headUT < seg.endUT) continue;
                // Below-surface descent conic -> drawn as a forward leg, not an arc.
                if (IsSegmentExcludedFromOrbitOwnership(seg, surface)) continue;
                // Overlap the half-open forward window.
                if (seg.startUT < forwardStopUT && seg.endUT > forwardWindowStartUT)
                    indices.Add(i);
            }
        }

        /// <summary>
        /// Constructs a fresh forward-arc <c>LineType.Continuous</c> VectorLine sized to hold exactly the
        /// arc's sample count (Step 3 C). One line PER forward segment (same Draw3D drawStart/drawEnd
        /// constraint as legs). Identical orbit-line style to the legs via
        /// <see cref="ApplyStockOrbitLineStyle"/> so the forward arc reads as one continuous line with the
        /// current stock arc and the legs.
        /// </summary>
        internal static VectorLine BuildForwardArcVectorLine(
            string recordingId, int arcIndex, int pointCount)
        {
            return BuildContinuousMapLine(
                "ParsekGhostForwardArc-" + recordingId + "-arc" + arcIndex, pointCount);
        }
    }
}
