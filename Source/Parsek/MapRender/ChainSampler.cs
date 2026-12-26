namespace Parsek.MapRender
{
    /// <summary>
    /// Phase 2 (design §6.3): the single, pure <c>(chain, liveUT) → GhostSample</c> resolver that
    /// collapses the old duplicated "(recording, UT) → where/what" resolvers into one.
    ///
    /// It REUSES the span clock through the existing, already-tested entry point
    /// <see cref="GhostPlaybackLogic.ResolveTrackingStationSampleUT"/> (which internally runs
    /// <c>DecideUnitMemberRender</c> → <c>TryComputeSpanLoopUT</c>, including loiter-cut decompression
    /// and the relaunch schedule). That function is pure and scene-agnostic, so the same mapping
    /// serves flight-map and the Tracking Station. For a non-looped member (not in any unit) it
    /// returns liveUT unchanged — the identity mapping the design requires for exact recordings.
    /// A per-instance overlap copy is the one exception: it is sampled at its own launch cycle's
    /// instant, resolved by the caller (<see cref="SampleAtOwnClock(PhaseChain, double)"/>).
    ///
    /// The sampler stays Unity-world-free: it resolves the assembled-chain UT, classifies coverage,
    /// and hands the segment + DriveUT downstream; world projection is the scene/treatment's job.
    /// </summary>
    internal static class ChainSampler
    {
        internal static GhostSample Sample(GhostRenderChain chain, double liveUT, GhostPlaybackLogic.LoopUnitSet units)
        {
            if (chain == null)
                return GhostSample.Outside();

            // Map live UT → assembled-chain UT via the reused span clock. The member's assembled
            // window is the chain's [WindowStartUT, WindowEndUT]; renderHidden = the span clock parked
            // the member outside its window (pre-launch / inter-cycle tail) → render nothing.
            double sampleUT = GhostPlaybackLogic.ResolveTrackingStationSampleUT(
                chain.CommittedIndex,
                chain.WindowStartUT,
                chain.WindowEndUT,
                liveUT,
                units,
                out bool renderHidden);

            if (renderHidden)
                return GhostSample.Outside();

            return ClassifyAt(chain, sampleUT);
        }

        /// <summary>
        /// Sample at a recorded instant the caller already resolved, with no span clock and no
        /// descent stitch: the per-instance overlap copy, which replays its own launch cycle
        /// (<see cref="GhostMapPresence.TryResolveOverlapCopySampleUT"/>). The span clock gives one
        /// head per recording and the stitch is keyed to it, so neither can place a copy. A
        /// non-finite instant (the copy's own clock did not resolve) renders nothing.
        /// </summary>
        internal static GhostSample SampleAtOwnClock(GhostRenderChain chain, double sampleUT)
        {
            return chain == null || double.IsNaN(sampleUT) || double.IsInfinity(sampleUT)
                ? GhostSample.Outside()
                : ClassifyAt(chain, sampleUT);
        }

        /// <summary>The <see cref="PhaseChain"/> twin of
        /// <see cref="SampleAtOwnClock(GhostRenderChain, double)"/>; <see cref="PhaseChain.ClassifyCoverage"/>
        /// already places a non-finite instant outside.</summary>
        internal static GhostSample SampleAtOwnClock(PhaseChain chain, double sampleUT)
        {
            return chain == null ? GhostSample.Outside() : ClassifyAt(chain, sampleUT);
        }

        private static GhostSample ClassifyAt(GhostRenderChain chain, double sampleUT)
        {
            Coverage coverage = chain.ClassifyCoverage(sampleUT, out RenderSegment seg, out int index);
            switch (coverage)
            {
                case Coverage.InSegment:
                    return GhostSample.InSegment(seg, index, sampleUT);
                case Coverage.InInteriorGap:
                    return GhostSample.Gap(sampleUT, chain.GapStartUT(sampleUT),
                        GhostRenderChain.LeftOutCoastAt(chain.LeftOutCoasts, sampleUT),
                        chain.SegmentBeforeGap(sampleUT));
                default:
                    return GhostSample.Outside();
            }
        }

        /// <summary>
        /// Phase 3 (migration plan §5): the typed-spine variant of <see cref="Sample(GhostRenderChain,
        /// double, GhostPlaybackLogic.LoopUnitSet)"/> — maps live UT → assembled-chain UT with the SAME
        /// span clock, then classifies coverage against a <see cref="PhaseChain"/> instead of a
        /// <see cref="GhostRenderChain"/>, projecting the matched phase to the <see cref="RenderSegment"/>
        /// it emits (via <see cref="TrajectoryPhase.Emit"/>) so the downstream <see cref="GhostSample"/> is
        /// byte-identical to the legacy chain path for the same geometry.
        ///
        /// <para><b>ADDITIVE.</b> This does NOT replace the <see cref="GhostRenderChain"/> overload above
        /// (the flag-OFF spine still uses it). The two share the exact same span-clock call
        /// (<see cref="GhostPlaybackLogic.ResolveTrackingStationSampleUT"/>) and the same three-valued
        /// <see cref="Coverage"/> classification (<see cref="PhaseChain.ClassifyCoverage"/> mirrors
        /// <see cref="GhostRenderChain.ClassifyCoverage"/> exactly), so an InSegment frame projects the
        /// SAME <c>Treatment</c> / <c>FrameBodyName</c> / conic payload the assembler chain carried (proven
        /// by the Phase-2 byte-parity comparator), and the DriveUT / coverage / segment index match.</para>
        ///
        /// <para>The matched phase is projected through <see cref="TrajectoryPhase.Emit"/> with a
        /// <see cref="SampleContext"/> carrying the phase's anchor body (the same context
        /// <see cref="GeometryParityComparator.ProjectGeometry"/> uses), so a conic phase whose anchor /
        /// conic body is empty still resolves its frame name identically. A matched phase that emits NO
        /// geometry (only <see cref="HoldPhase"/>, which the factory never classifies as the in-segment
        /// owner because the assembler never produces a hold segment) is treated as an interior gap (hold
        /// the prior intent) rather than an in-segment draw — the same hold contract.</para>
        /// </summary>
        internal static GhostSample Sample(PhaseChain chain, double liveUT, GhostPlaybackLogic.LoopUnitSet units)
        {
            if (chain == null)
                return GhostSample.Outside();

            double sampleUT = GhostPlaybackLogic.ResolveTrackingStationSampleUT(
                chain.CommittedIndex,
                chain.WindowStartUt,
                chain.WindowEndUt,
                liveUT,
                units,
                out bool renderHidden);

            if (renderHidden)
                return GhostSample.Outside();

            // Phase 6 (the ONE cross-member geometric seam): a re-aim looped landing's descent member is
            // joined to its transfer member over a Rigid + G1 orbit<->landing seam by the
            // CrossMemberSeamStitcher. It composes AFTER the span-clock remap above and re-resolves the
            // descent clock from liveUT itself (it never consumed the remapped sampleUT - review N9 dropped
            // that parameter). The stitcher OWNS the swept-deorbit-head / captureShift / per-leg head-gate
            // clock (so those identifiers stay out of this file and the Phase-3 source-gate stays GREEN);
            // this call names none of them. It returns false for every non-descent member / non-re-aim unit
            // (byte-identical). NOTE the PRODUCTION sub-surface retire gate is the span-clock resolver's
            // renderHidden above (GhostPlaybackLogic.SpanClock resolves the descent head itself and hides a
            // Done / out-of-slice descent member BEFORE this stitcher is ever reached); the stitcher
            // returning false WITHOUT a held sample past the clip is defense-in-depth behind that gate, not
            // the load-bearing retire. The base coverage path below is unchanged for everything else.
            if (CrossMemberSeamStitcher.TryStitchDescentSeam(chain, liveUT, units, out GhostSample stitched))
                return stitched;

            return ClassifyAt(chain, sampleUT);
        }

        private static GhostSample ClassifyAt(PhaseChain chain, double sampleUT)
        {
            Coverage coverage = chain.ClassifyCoverage(sampleUT, out TrajectoryPhase phase, out int index);
            switch (coverage)
            {
                case Coverage.InSegment:
                    // Project the matched phase to the RenderSegment it emits — the SAME projection the
                    // Phase-2 comparator uses (anchor body as the SampleContext fallback) so the geometry
                    // fields are byte-identical to the assembler chain. A phase with no geometry this frame
                    // (HoldPhase) yields nothing → fall to the gap (hold) contract.
                    if (TryProjectInSegment(phase, sampleUT, index, out GhostSample inSegment))
                        return inSegment;
                    return GhostSample.Gap(sampleUT, phase.StartUt);
                case Coverage.InInteriorGap:
                    return TrySampleTracedLeadIn(chain, sampleUT, out GhostSample leadIn)
                        ? leadIn
                        : GhostSample.Gap(sampleUT, chain.GapStartUt(sampleUT),
                            GhostRenderChain.LeftOutCoastAt(chain.LeftOutCoasts, sampleUT),
                            chain.SegmentBeforeGap(sampleUT));
                default:
                    return GhostSample.Outside();
            }
        }

        // A recording starts at its branch point (a dock, an undock) and its first sample follows a
        // physics tick or more later. In that gap the ghost has no prior intent to hold, so a hidden
        // decision would leave it to the stock line of its end orbit for those frames. A traced first
        // phase at most one sample interval ahead owns them already. A conic first phase does not: its
        // orbit has no bounds at this instant, and the line would go off instead.
        private static bool TrySampleTracedLeadIn(PhaseChain chain, double sampleUT, out GhostSample sample)
        {
            sample = default(GhostSample);
            if (chain.PhaseCount == 0)
                return false;
            TrajectoryPhase first = chain.Phases[0];
            double ahead = first.StartUt - sampleUT;
            return ahead > 0.0 && ahead <= ProximityRateSelector.MidInterval
                && TryProjectInSegment(first, sampleUT, 0, out sample)
                && sample.Treatment == Treatment.TracedPath;
        }

        // Project the located phase's first emitted RenderSegment into an InSegment GhostSample. Returns
        // false when the phase is null or emits no geometry (a HoldPhase), so the caller holds the prior
        // intent. Review N6: the projection is CACHED on the phase (TryGetFirstEmittedSegmentCached) -
        // Emit is UT-independent (no implementation reads ctx.SampleUt; pinned by the two-UT sampler
        // test), so re-running the Emit iterator per ghost per frame only allocated. The projection
        // context inside the cache is StartUt + the anchor-body fallback, the SAME projection
        // GeometryParityComparator.ProjectGeometry uses; the REAL per-frame sampleUT still flows into the
        // GhostSample (the drive clock), so downstream is byte-identical.
        private static bool TryProjectInSegment(
            TrajectoryPhase phase, double sampleUT, int index, out GhostSample sample)
        {
            sample = default(GhostSample);
            if (phase == null)
                return false;

            if (!phase.TryGetFirstEmittedSegmentCached(out RenderSegment seg))
                return false;
            sample = GhostSample.InSegment(seg, index, sampleUT);
            return true;
        }
    }
}
